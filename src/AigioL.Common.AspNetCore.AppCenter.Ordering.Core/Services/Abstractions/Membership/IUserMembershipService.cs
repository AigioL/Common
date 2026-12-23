using AigioL.Common.AspNetCore.AppCenter.Entities;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Entities;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Entities.Membership;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Models;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Models.Membership;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Repositories.Abstractions.Membership;
using AigioL.Common.Models;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;
using Order = AigioL.Common.AspNetCore.AppCenter.Ordering.Entities.Order;

namespace AigioL.Common.AspNetCore.AppCenter.Ordering.Services.Abstractions.Membership;

public interface IUserMembershipService
{
    /// <summary>
    /// 创建会员业务订单
    /// </summary>
    Task<string?> CreateMembershipOrderAsync(
#if !USE_NUM_UID
        Guid userId,
#else
        long userId,
#endif
        MembershipGoods goods,
        Guid? channelPackageId,
        string? orderId = null,
        CancellationToken cancellationToken = default,
        Guid? limitedTimeActivityId = null,
        OrderPromotionFlags promotionFlags = OrderPromotionFlags.None);

    /// <summary>
    /// 使用 CDKey 兑换会员
    /// </summary>
    Task<ApiRsp<TContent?>> CreateByCDKeyAsync<TContent>(
        Func<bool, UserMembershipChangeRecord, ApiRsp<TContent?>> getResult,
        string ip,
        ILogger logger,
        IConnectionMultiplexer conn,
        IDistributedCache cache,
        IMembershipProductKeyRecordRepository membershipProductKeyRecordRepo,
        IMembershipGoodsRepository membershipGoodsRepo,
#if !USE_NUM_UID
        Guid userId,
#else
        long userId,
#endif
        Guid cdKey,
        Guid? channelPackageId,
        bool isTimeSpan = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 创建会员业务订单（分销渠道）
    /// </summary>
    Task<ApiRsp<(string orderId, OrderStatus orderStatus)?>> CreateMembershipOrderByDistributionAsync(
#if !USE_NUM_UID
        Guid userId,
#else
        long userId,
#endif
        MembershipGoods goods,
        decimal amountReceived,
        int? orderBusinessTypeId = null,
        (Guid bindPCUserId, TimeSpan? bindPCUserExpirePeriod)? bindPCUser = null,
        CancellationToken cancellationToken = default);

    #region SubscribeHandle / 支付订单通知处理

    /// <summary>
    /// 支付成功处理
    /// </summary>
    Task<bool> OrderPaymentSuccessHandleAsync(string orderId);

    /// <summary>
    /// 退款处理
    /// </summary>
    Task<bool> OrderPaymentRefundedHandleAsync(string orderId, Guid? bindPCUserId = null);

    /// <summary>
    /// 退款处理 V2，返回值信息更多
    /// </summary>
    Task<ApiRsp<
#if !USE_NUM_UID
        Guid?
#else
        long?
#endif
        >> OrderPaymentRefundedHandleV2Async(string orderId, Guid? bindPCUserId = null);

    /// <summary>
    /// 取消订单处理
    /// </summary>
    Task<bool> OrderPaymentCancelHandleAsync(string orderId);

    #endregion

    #region MerchantDeduction / 商户扣款（连续订阅处理）

    /// <summary>
    /// 商户签约扣款时创建业务订单
    /// </summary>
    Task<Order?> CreateMembershipOrderByMerchantDeductionAsync(MerchantDeductionAgreement agreement);

    /// <summary>
    /// 签约商户扣款成功时处理
    /// </summary>
    Task<bool> SignMerchantDeductionSuccessHandleAsync(string agreementNo);

    /// <summary>
    /// 解约商户扣款成功时处理
    /// </summary>
    Task<bool> UnSignMerchantDeductionSuccessHandleAsync(string agreementNo);

    #endregion

    /// <summary>
    /// 刷新用户会员信息缓存
    /// </summary>
    Task<bool> RefreshUserMembershipCacheAsync(
#if !USE_NUM_UID
        Guid userId
#else
        long userId
#endif
        );

    /// <summary>
    /// 编辑用户会员时长并刷新用户会员信息缓存
    /// </summary>
    Task<bool> EditUserMembershipWithRefreshUserMembershipCacheAsync(
#if !USE_NUM_UID
        Guid userId,
#else
        long userId,
#endif
        Guid? bmUserId,
        DateTimeOffset? endTime,
        TimeSpan? timeSpan,
        string? note);

    /// <summary>
    /// 编辑用户按量付费时长并刷新用户会员信息缓存
    /// </summary>
    /// <param name="userId">用户 Id</param>
    /// <param name="bmUserId">操作的后台用户 Id</param>
    /// <param name="payAsYoGo">按量付费时长的目标值，与 <paramref name="timeSpan"/> 二选一</param>
    /// <param name="timeSpan">按量付费时长的增量值（正数增加、负数减少），与 <paramref name="payAsYoGo"/> 二选一</param>
    /// <param name="note">变更原因</param>
    Task<bool> EditUserPayAsYoGoWithRefreshUserMembershipCacheAsync(
#if !USE_NUM_UID
        Guid userId,
#else
        long userId,
#endif
        Guid? bmUserId,
        TimeSpan? payAsYoGo,
        TimeSpan? timeSpan,
        string? note);
}
