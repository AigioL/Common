using AigioL.Common.AspNetCore.AppCenter.Constants;
using AigioL.Common.AspNetCore.AppCenter.Entities;
using AigioL.Common.AspNetCore.AppCenter.Helpers.Sms;
using AigioL.Common.AspNetCore.AppCenter.Identity.Models.Request;
using AigioL.Common.AspNetCore.AppCenter.Identity.Services.Abstractions;
using AigioL.Common.AspNetCore.AppCenter.Models;
using AigioL.Common.AspNetCore.AppCenter.Models.Abstractions;
using AigioL.Common.AspNetCore.AppCenter.Services.Abstractions;
using AigioL.Common.Models;
using GameTrainer.Models;
using GameTrainer.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace AigioL.Common.AspNetCore.AppCenter.Identity.Controllers;

/// <summary>
/// 短信、邮箱验证码终结点
/// </summary>
public static partial class VerificationCodesController
{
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
            var address = context.Connection.RemoteIpAddress;
            if (address != null)
            {
                if (address.IsIPv4MappedToIPv6)
                    address = address.MapToIPv4();
                var connection = context.RequestServices.GetRequiredService<IConnectionMultiplexer>();

                if (await connection.GetDatabase(CacheKeys.RedisHashDataDb)
                    .HashExistsAsync(CacheKeys.SmsIpBlacklistHashKey, address.ToString()))
                {
                    return ApiRsp.Ok(true);
                }
                //switch (request.Type)
                //{
                //    case SmsCodeType.ChangePhoneNumberNew:
                //    case SmsCodeType.ChangePhoneNumberValidation:
                //    case SmsCodeType.BindPhoneNumber:
                //    case SmsCodeType.BindEmail:
                //    case SmsCodeType.ChangeEmail:
                //    case SmsCodeType.Login:
                //    case SmsCodeType.Register:
                //    case SmsCodeType.ResetPassword:
                //    case SmsCodeType.SetPassword:
                if (request.Type != SmsCodeType.LoginOrRegister)
                {
                    var store = context.RequestServices.GetRequiredService<ISmsIpBlacklistStore>();
                    if (!await store.SaveAsync(null, address.ToString(), "自动封禁：请求换绑手机号验证码", context.RequestAborted))
                        await store.SynchronizeAsync(true, context.RequestAborted);

                    context.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger(typeof(VerificationCodesController))
                        .LogWarning("请求换绑手机号验证码，已封禁短信 IP {Address}", address);
                    return ApiRsp.Ok(true);
                }
                //}
            }
            else
            {
                return ApiRsp.Ok(true);
            }

            //var keyValuePairRepo = context.RequestServices.GetRequiredService<IKeyValuePairRepository>();
            //var distributedCache = context.RequestServices.GetRequiredService<IDistributedCache>();
            //var smsRiskControl = await keyValuePairRepo.GetAsync<MSRiskControlModel>(
            //    distributedCache, "短信风控", MSRiskControlJsonSerializerContext.Default.MSRiskControlModel, context.RequestAborted);
            //if (smsRiskControl == null || string.IsNullOrWhiteSpace(smsRiskControl.Key) || string.IsNullOrWhiteSpace(smsRiskControl.Value))
            //{
            //    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(VerificationCodesController));
            //    logger.LogWarning("短信风控配置不存在或无效");
            //    ApiRsp upgrade = "请升级客户端";
            //    upgrade.SetHttpContext(context);
            //    return upgrade;
            //}
            //if (!context.Request.Headers.TryGetValue(smsRiskControl.Key, out var headerValues) ||
            //    headerValues.Count != 1 || !string.Equals(headerValues[0], smsRiskControl.Value, StringComparison.Ordinal))
            //{
            //    ApiRsp upgrade = "请升级客户端";
            //    upgrade.SetHttpContext(context);
            //    return upgrade;
            //}

            var r = await SmsHelper.SendSms<TAppSettings, User, IUserManager2>(context, request.PhoneNumber, request.PhoneNumberRegionCode, request.Type);
            r.SetHttpContext(context);
            return r;
        }).WithDescription("发送短信验证码，请求头须匹配短信风控配置")
        .WithRequiredSecurityKey();
        routeGroup.MapPost("email", async (HttpContext context,
            [FromBody] SendEmailCodeRequest request) =>
        {
            var r = await SendEmailOtp(context, request.Email, request.Type);
            r.SetHttpContext(context);
            return r;
        }).WithDescription("发送邮件验证码")
        .WithRequiredSecurityKey();
        //#if DEBUG
        routeGroup.MapPost("sms-test", async (HttpContext context) =>
        {
            ApiRsp r = "测试加密接口";
            r.SetHttpContext(context);
            return r;
        }).WithDescription("测试加密接口")
        .WithRequiredSecurityKey();
        //#endif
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
