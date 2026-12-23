using System;

namespace AigioL.Common.AspNetCore.AppCenter.Ordering.Models;

/// <summary>
/// 订单优惠活动标识
/// </summary>
[Flags]
public enum OrderPromotionFlags
{
    None = 0,
    /// <summary>
    /// 优惠券
    /// </summary>
    Coupon = 1 << 0,
    /// <summary>
    /// 满减
    /// </summary>
    FullReduction = 1 << 1,
    /// <summary>
    /// 折扣
    /// </summary>
    Discount = 1 << 2,
    /// <summary>
    /// 积分商城
    /// </summary>
    PointsMall = 1 << 3,
    /// <summary>
    /// 赠品活动
    /// </summary>
    Gift = 1 << 4,
    /// <summary>
    /// 买一送一
    /// </summary>
    BuyOneGetOne = 1 << 5,
}
