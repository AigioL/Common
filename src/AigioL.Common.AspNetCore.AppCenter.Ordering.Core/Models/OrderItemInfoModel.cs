namespace AigioL.Common.AspNetCore.AppCenter.Ordering.Models;

public class OrderItemInfoModel
{
    public required string Id { get; set; }

    /// <summary>
    /// 订单号
    /// </summary>
    public string OrderNumber { get => Id; set => Id = value; } // 兼容旧数据结构

    /// <summary>
    /// 订单状态
    /// </summary>
    public OrderStatus Status { get; set; }

    /// <summary>
    /// 订单超时时间
    /// </summary>
    public DateTimeOffset Timeout { get; set; }

    /// <summary>
    /// 支付时间
    /// </summary>
    public DateTimeOffset? PaymentTime { get; set; }

    /// <summary>
    /// 业务类型，关联的支付业务类型枚举
    /// </summary>
    public int BusinessType { get; set; }

    /// <summary>
    /// 订单优惠活动标识
    /// </summary>
    public OrderPromotionFlags Promotions { get; set; }

    /// <summary>
    /// 应收金额
    /// </summary>
    public decimal AmountReceivable { get; set; }

    /// <summary>
    /// 订单备注
    /// </summary>
    public string? Note { get; set; }

    /// <inheritdoc cref="Note"/> 
    public string? Remarks { get => Note; set => Note = value; } // 兼容旧数据结构

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTimeOffset CreateTime { get; set; }
}