namespace AigioL.Common.AspNetCore.AppCenter.Ordering.Models.Payment;

/// <summary>
/// 订单已扫码信息
/// </summary>
/// <param name="OrderNumber">订单号</param>
/// <param name="UserId">用户 Id</param>
/// <param name="PaymentPlatform">支付平台</param>
public sealed record PaymentScannedInfo(string OrderNumber, Guid UserId, PaymentType PaymentPlatform);
