using AigioL.Common.AspNetCore.AppCenter.Constants;
using AigioL.Common.AspNetCore.AppCenter.Entities;
using AigioL.Common.AspNetCore.AppCenter.Helpers.Sms;
using AigioL.Common.AspNetCore.AppCenter.Identity.Models.Request;
using AigioL.Common.AspNetCore.AppCenter.Identity.Services.Abstractions;
using AigioL.Common.AspNetCore.AppCenter.Models;
using AigioL.Common.AspNetCore.AppCenter.Models.Abstractions;
using AigioL.Common.AspNetCore.AppCenter.Properties;
using AigioL.Common.AspNetCore.AppCenter.Services.Abstractions;
using AigioL.Common.Models;
using GameTrainer.Models;
using GameTrainer.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace AigioL.Common.AspNetCore.AppCenter.Identity.Controllers;

/// <summary>
/// 短信、邮箱验证码终结点
/// </summary>
public static partial class VerificationCodesController
{
    static readonly TimeSpan ActivationIpLockoutTimeSpan = TimeSpan.FromMinutes(10);

    static bool IsChinaMobileNumber(string? phoneNumber) =>
        phoneNumber is { Length: 11 } &&
        phoneNumber[0] == '1' &&
        phoneNumber[1] is >= '3' and <= '9' &&
        !phoneNumber.AsSpan(2).ContainsAnyExceptInRange('0', '9');

    public static void MapIdentityVerificationCodesV5<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TAppSettings>(
        this IEndpointRouteBuilder b,
        [StringSyntax("Route")] string pattern = "identity/v5/vcodes")
        where TAppSettings : class, IDisableSms
    {
        var routeGroup = b.MapGroup(pattern)
            .AllowAnonymous();

        routeGroup.MapPost("sms", async (HttpContext context,
            [FromBody] SendSmsRequest request) =>
        {
            ApiRsp Success() => ((ApiRsp)true).SetHttpContext(context);

            var address = context.Connection.RemoteIpAddress;
            if (address == null)
            {
                return Success();
            }
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();

            var cache = context.RequestServices.GetRequiredService<IDistributedCache>();
            // IP Redis 键检查周期内失败次数过多限制
            var ipCacheKey = $"SMSActivation_Ip_[{address}]";
            var ipAccessFailedCountB = await cache.GetAsync(ipCacheKey, context.RequestAborted);
            var ipAccessFailedCount = ipAccessFailedCountB == null ? 0 : BinaryPrimitives.ReadInt32BigEndian(ipAccessFailedCountB);
            if (ipAccessFailedCount >= CacheKeys.MaxIpAccessFailedCount)
            {
                return ((ApiRsp)HttpStatusCode.TooManyRequests).SetHttpContext(context);
            }
            async Task AddErrorCount()
            {
                var ipAccessFailedCountS = new byte[sizeof(int)];
                BinaryPrimitives.WriteInt32BigEndian(ipAccessFailedCountS, ipAccessFailedCount + 1);
                await cache.SetAsync(ipCacheKey, ipAccessFailedCountS, new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = ActivationIpLockoutTimeSpan,
                }, CancellationToken.None);
            }

            var connection = context.RequestServices.GetRequiredService<IConnectionMultiplexer>();
            if (await connection.GetDatabase(CacheKeys.RedisHashDataDb)
                .HashExistsAsync(CacheKeys.SmsIpBlacklistHashKey, address.ToString()))
            {
                await AddErrorCount();
                if (!IsChinaMobileNumber(request.PhoneNumber))
                    return ((ApiRsp)ModelValidationErrors.请输入正确的手机号码哦).SetHttpContext(context);
                return Success();
            }

            if (request.Type != SmsCodeType.LoginOrRegister)
            {
                var store = context.RequestServices.GetRequiredService<ISmsIpBlacklistStore>();
                if (!await store.SaveAsync(null, address.ToString(), $"自动封禁：请求非注册 手机号码 {request.PhoneNumber}", context.RequestAborted))
                    await store.SynchronizeAsync(true, context.RequestAborted);
                context.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(VerificationCodesController))
                    .LogWarning("请求非注册，已封禁短信 IP {Address} 手机号码 {PhoneNumber}", address, request.PhoneNumber);
                await AddErrorCount();
                return Success();
            }
            //var keyValuePairRepo = context.RequestServices.GetRequiredService<IKeyValuePairRepository>();
            //var smsRiskControl = await keyValuePairRepo.GetAsync<MSRiskControlModel>(
            //    cache, "短信风控", MSRiskControlJsonSerializerContext.Default.MSRiskControlModel, context.RequestAborted);
            //if (smsRiskControl == null || string.IsNullOrWhiteSpace(smsRiskControl.Key) || string.IsNullOrWhiteSpace(smsRiskControl.Value))
            //{
            //    context.RequestServices.GetRequiredService<ILoggerFactory>()
            //        .CreateLogger(typeof(VerificationCodesController))
            //        .LogWarning("短信风控配置不存在或无效");
            //    await AddErrorCount();
            //    return Success();
            //}
            //if (!context.Request.Headers.TryGetValue(smsRiskControl.Key, out var headerValues) ||
            //    headerValues.Count != 1 || !string.Equals(headerValues[0], smsRiskControl.Value, StringComparison.Ordinal))
            //{
            //    await AddErrorCount();
            //    return Success();
            //}

            var r = await SmsHelper.SendSms<TAppSettings, User, IUserManager2>(context, request.PhoneNumber, request.PhoneNumberRegionCode, request.Type);
            r.SetHttpContext(context);
            if (!r.IsSuccess())
            {
                await AddErrorCount();
            }
            return r;
        }).WithDescription("发送短信验证码")
        .WithRequiredSecurityKey();
        routeGroup.MapPost("email", async (HttpContext context,
            [FromBody] SendEmailCodeRequest request) =>
            {
                var r = await SendEmailOtp(context, request.Email, request.Type);
                r.SetHttpContext(context);
                return r;
            }).WithDescription("发送邮件验证码")
            .WithRequiredSecurityKey();
#if DEBUG
        routeGroup.MapPost("sms-test", async (HttpContext context,
            [FromBody] SendSmsRequest request) =>
        {
            var r = await SmsHelper.SendSms<TAppSettings, User, IUserManager2>(context, request.PhoneNumber, request.PhoneNumberRegionCode, request.Type);
            r.SetHttpContext(context);
            if (!r.IsSuccess() && context.Connection.RemoteIpAddress is { } address)
            {
                if (address.IsIPv4MappedToIPv6)
                    address = address.MapToIPv4();
                var cache = context.RequestServices.GetRequiredService<IDistributedCache>();
                var ipCacheKey = $"SMSActivation_Ip_[{address}]";
                var countBytes = await cache.GetAsync(ipCacheKey, context.RequestAborted);
                var count = countBytes == null ? 0 : BinaryPrimitives.ReadInt32BigEndian(countBytes);
                var newCountBytes = new byte[sizeof(int)];
                BinaryPrimitives.WriteInt32BigEndian(newCountBytes, count + 1);
                await cache.SetAsync(ipCacheKey, newCountBytes, new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = ActivationIpLockoutTimeSpan,
                }, CancellationToken.None);
            }
            return r;
        }).WithDescription("直接测试发送短信验证码，可能发送真实短信");
#endif
    }

    /// <summary>
    /// 发送邮件验证码
    /// </summary>
    internal static async Task<ApiRsp> SendEmailOtp(
        HttpContext context,
        string email,
        SmsCodeType type)
    {
        await Task.CompletedTask;
        return "TODO: 待完成";
        //SendEmailOtpCoreAsync(this, logger, connection, authMessageRecordRepo, request);
    }
}
