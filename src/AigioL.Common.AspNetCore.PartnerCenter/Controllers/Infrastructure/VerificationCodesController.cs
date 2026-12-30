using AigioL.Common.AspNetCore.AdminCenter.Models;
using AigioL.Common.AspNetCore.AppCenter.Constants;
using AigioL.Common.AspNetCore.AppCenter.Entities;
using AigioL.Common.AspNetCore.AppCenter.Helpers.Sms;
using AigioL.Common.AspNetCore.AppCenter.Identity.Services.Abstractions;
using AigioL.Common.AspNetCore.AppCenter.Models;
using AigioL.Common.AspNetCore.AppCenter.Models.Abstractions;
using AigioL.Common.AspNetCore.AppCenter.Properties;
using AigioL.Common.AspNetCore.PartnerCenter.Entities;
using AigioL.Common.Models;
using AigioL.Common.Primitives.Columns;
using AigioL.Common.SmsSender.Services.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Cryptography;

namespace AigioL.Common.AspNetCore.PartnerCenter.Controllers.Infrastructure;

static partial class VerificationCodesController
{
    static readonly TimeSpan ActivationIpLockoutTimeSpan = TimeSpan.FromMinutes(10);

    static bool IsChinaMobileNumber(string? phoneNumber) =>
        phoneNumber is { Length: PhoneNumberHelper.ChineseMainlandPhoneNumberLength } &&
        phoneNumber[0] == '1' &&
        phoneNumber[1] is >= '3' and <= '9' &&
        !phoneNumber.AsSpan(2).ContainsAnyExceptInRange('0', '9');

    internal static void MapIdentityVerificationCodesV5_PC<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TAppSettings>(
        this IEndpointRouteBuilder b)
        where TAppSettings : class, IDisableSms
    {
        // 👇 与旧 KolLoginController 保持路由兼容
        b.MapPost("sms/send", async (HttpContext context,
             [FromBody] string[] args) =>
        {
            var r = await SendSmsAsync<TAppSettings>(context, args);
            return r.SetHttpContext(context);
        }).WithDescription("合作伙伴后台用户发送短信验证码")
        .AllowAnonymous();
    }

    static async Task<BMApiRsp> SendSmsAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TAppSettings>(
        HttpContext context,
        string[] args)
        where TAppSettings : class, IDisableSms
    {
        ApiRsp Success() => ((ApiRsp)true).SetHttpContext(context);
        var address = context.Connection.RemoteIpAddress;
        if (address == null)
        {
            return Success();
        }
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (args.Length < 1 || string.IsNullOrWhiteSpace(args[0]))
        {
            return "手机号不能为空";
        }


        var cache = context.RequestServices.GetRequiredService<IDistributedCache>();
        var connection = context.RequestServices.GetRequiredService<IConnectionMultiplexer>();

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
        try
        {

            var appSettings = context.RequestServices.GetRequiredService<IOptions<BMAppSettings>>().Value;

            var rsaPrivateKey = appSettings.AdminRSAPrivateKey;
            ArgumentNullException.ThrowIfNull(rsaPrivateKey);
            var rsaParameters = RSAUtils.ReadParameters(rsaPrivateKey);
            using var rsa = RSA.Create(rsaParameters);

            var phoneNumber = rsa.BMDecrypt(args[0]);
            var phoneNumberRegionCode = args.Length > 1 ? rsa.BMDecrypt(args[1]) : IPhoneNumber.DefaultPhoneNumberRegionCode;


            if (await connection.GetDatabase(CacheKeys.RedisHashDataDb)
                    .HashExistsAsync(CacheKeys.SmsIpBlacklistHashKey, address.ToString()))
            {
                await AddErrorCount();
                if (!IsChinaMobileNumber(phoneNumber) || phoneNumberRegionCode.Length != 6)
                {
                    await AddErrorCount();
                    return ((ApiRsp)ModelValidationErrors.请输入正确的手机号码哦).SetHttpContext(context);
                }

                await AddErrorCount();
                return Success();
            }

            var type = SmsCodeType.Login;

            var r = await SmsHelper.SendSms<TAppSettings, PCUser, IIdentityUserManager<PCUser>, Guid>(context, phoneNumber, phoneNumberRegionCode, type, setUserId: SetUserId);
            return r;
        }
        catch
        {
            await AddErrorCount();
            return Success();
        }



    }

    static void SetUserId(AuthMessageRecord record, Guid userId)
    {
        record.PCUserId = userId;
    }
}
