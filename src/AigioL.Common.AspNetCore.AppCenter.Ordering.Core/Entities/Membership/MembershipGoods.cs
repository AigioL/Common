using AigioL.Common.AspNetCore.AdminCenter.Entities.Abstractions;
using AigioL.Common.AspNetCore.AppCenter.Entities;
using AigioL.Common.AspNetCore.AppCenter.Identity.Models.Membership;
using AigioL.Common.AspNetCore.AppCenter.Models;
using AigioL.Common.Primitives.Columns;
using AigioL.Common.Primitives.Entities.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.ComponentModel.DataAnnotations.Schema;

namespace AigioL.Common.AspNetCore.AppCenter.Ordering.Entities.Membership;

/// <summary>
/// 会员商品表实体类
/// </summary>
[Table("MembershipGoods")]
[EntityTypeConfiguration(typeof(EntityTypeConfiguration))]
public partial class MembershipGoods :
    OperatorBaseEntity<Guid>,
    INote,
    ICreateTime,
    IUpdateTime,
    ISort,
    INEWSEQUENTIALID
{
    /// <summary>
    /// 商品名称
    /// </summary>
    [Comment("商品名称")]
    public required string GoodsName { get; set; }

    /// <summary>
    /// 商品编号
    /// </summary>
    [Comment("商品编号")]
    public required string GoodsNo { get; set; }

    /// <summary>
    /// 会员订阅类型，跟随变更记录更新
    /// </summary>
    [Comment("会员订阅类型")]
    public MembershipLicenseFlags MemberLicenseType { get; set; }

    /// <summary>
    /// 充值天数
    /// </summary>
    [Comment("充值天数")]
    [Obsolete("use RechargeTimeSpan")]
    public int RechargeDays { get; set; }

    /// <summary>
    /// 充值时间跨度
    /// </summary>
    [Comment("充值时间跨度")]
    public TimeSpan RechargeTimeSpan { get; set; }

    /// <summary>
    /// 按量付费的会员时长
    /// </summary>
    [Comment("按量付费的会员时长")]
    public TimeSpan PayAsYoGo { get; set; }

    /// <summary>
    /// 首充原价
    /// </summary>
    [Precision(18, 4)]
    [Comment("首充原价")]
    public decimal? FirstPrice { get; set; }

    /// <summary>
    /// 首充当前价格
    /// </summary>
    [Precision(18, 4)]
    [Comment("首充当前价格")]
    public decimal? FirstCurrentPrice { get; set; }

    /// <summary>
    /// 原价
    /// </summary>
    [Precision(18, 4)]
    [Comment("原价")]
    public decimal Price { get; set; }

    /// <summary>
    /// 当前价格
    /// </summary>
    [Precision(18, 4)]
    [Comment("当前价格")]
    public decimal CurrentPrice { get; set; }

    /// <summary>
    /// 是否上架
    /// </summary>
    [Comment("是否上架")]
    public bool Enable { get; set; }

    /// <summary>
    /// 是否可购买（上架商品默认可购买，下架后可单独设置是否可购买）
    /// </summary>
    [Comment("是否可购买")]
    public bool CanPurchase { get; set; }

    /// <summary>
    /// 是否必须通过下单来源购买（目前支持限时活动）
    /// </summary>
    [Comment("是否必须通过下单来源购买")]
    public bool RequireOrderSource { get; set; }

    /// <summary>
    /// 检查是否提供了所需的下单来源；活动有效性需另行校验。
    /// </summary>
    public string? ValidateOrderSource(Guid? limitedTimeActivityId)
        => RequireOrderSource && (!limitedTimeActivityId.HasValue || limitedTimeActivityId.Value == Guid.Empty)
            ? "该商品必须通过活动下单"
            : null;

    /// <inheritdoc/>
    [Comment("排序")]
    public long Sort { get; set; }

    /// <inheritdoc/>
    [Comment("备注")]
    public string? Note { get; set; }

    /// <summary>
    /// 商家扣款协议
    /// </summary>
    public virtual List<MerchantDeductionAgreementConfiguration> MerchantDeductionAgreementConfigurations { get; set; } = null!;

    /// <summary>
    /// 会员充值业务订单
    /// </summary>
    public virtual List<MembershipBusinessOrder> MembershipBusinessOrders { get; set; } = null!;

    /// <summary>
    /// 会员商品用户首次购买记录
    /// </summary>
    public virtual List<MembershipGoodsUserFirstRecord> MembershipGoodsUserFirstRecords { get; set; } = null!;

    public sealed class EntityTypeConfiguration : EntityTypeConfiguration<MembershipGoods>
    {
        public override void Configure(EntityTypeBuilder<MembershipGoods> builder)
        {
            base.Configure(builder);

            builder.HasMany<MerchantDeductionAgreementConfiguration>(x => x.MerchantDeductionAgreementConfigurations)
                .WithMany()
                .UsingEntity<MembershipGoodsMDARelation>(
                    j => j.HasOne(x => x.MerchantDeductionAgreementConfiguration)
                        .WithMany()
                        .HasForeignKey(x => x.MerchantDeductionAgreementConfigurationId),
                    j => j.HasOne(x => x.MembershipGoods)
                        .WithMany()
                        .HasForeignKey(x => x.MembershipGoodsId),
                    j =>
                        j.HasKey(x => new { x.MembershipGoodsId, x.MerchantDeductionAgreementConfigurationId })
                );

            builder.HasMany<User>()
                .WithMany()
                .UsingEntity<MembershipGoodsUserFirstRecord>(
                    j => j.HasOne(x => x.User)
                        .WithMany()
                        .HasForeignKey(x => x.UserId),
                    j => j.HasOne(x => x.MembershipGoods)
                        .WithMany(x => x.MembershipGoodsUserFirstRecords)
                        .HasForeignKey(x => x.MembershipGoodsId),
                    j =>
                        j.HasKey(x => new { x.MembershipGoodsId, x.UserId })
                );
        }
    }
}