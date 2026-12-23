using AigioL.Common.AspNetCore.AppCenter.Models;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Data.Abstractions;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Entities;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Entities.Membership;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Models;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Models.Payment;
using AigioL.Common.AspNetCore.AppCenter.Ordering.Repositories.Abstractions;
using AigioL.Common.EntityFrameworkCore.Extensions;
using AigioL.Common.Primitives.Models;
using AigioL.Common.Primitives.Models.Abstractions;
using AigioL.Common.Repositories.EntityFrameworkCore.Abstractions;
using AutoMapper;
using AutoMapper.QueryableExtensions;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace AigioL.Common.AspNetCore.AppCenter.Ordering.Repositories;

sealed partial class OrderRepository<TDbContext> :
    Repository<TDbContext, Order, string>,
    IOrderRepository
    where TDbContext : DbContext, IOrderingDbContext
{
    public OrderRepository(TDbContext dbContext, IServiceProvider serviceProvider) : base(dbContext, serviceProvider)
    {
    }

    public async Task<OrderDetailModel?> GetOrderInfo(
        string orderId,
#if !USE_NUM_UID
        Guid userId,
#else
        long userId,
#endif
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderId))
        {
            return null;
        }

        var query = db.Orders.AsNoTrackingWithIdentityResolution()
            .Where(a => a.UserId == userId)
            .Where(a => a.Id == orderId);

        var orderInfo = await query
            .Select(ProjectToMapper.OrderDetailModelExpr)
            .SingleOrDefaultAsync(cancellationToken);

        if (orderInfo != null)
        {
            //BizOrderInfoDTO? businessOrderInfo = orderInfo.BusinessType switch
            //{
            //    OrderBusinessType.GiftCardRecharge => await db.Set<GiftsCardRechargeBusinessOrder>()
            //        .Where(a => a.GenericOrderId == orderId)
            //        .ProjectTo<GiftsCardRechargeBizOrderInfoDTO>(mapper.ConfigurationProvider)
            //        .SingleOrDefaultAsync(RequestAborted),

            //    OrderBusinessType.SelfServiceGiftCardRecharge => null,

            //    OrderBusinessType.BalanceTransactionRecharge => await db.Set<BalanceTradeRechargeBusinessOrder>()
            //        .Where(a => a.GenericOrderId == orderId)
            //        .ProjectTo<BalanceTradeRechargeBizOrderInfoDTO>(mapper.ConfigurationProvider)
            //        .SingleOrDefaultAsync(RequestAborted),

            //    _ => null,
            //};

            //orderInfo.BusinessOrderInfo = businessOrderInfo;
        }

        return orderInfo;
    }

    public async Task<OrderStatus> GetOrderStatusAsync(string orderId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderId))
        {
            throw new ArgumentNullException(nameof(orderId));
        }
        var query = db.Orders.AsNoTrackingWithIdentityResolution()
            .Where(a => a.Id == orderId)
            .Select(a => a.Status);
        var status = await query.SingleOrDefaultAsync(cancellationToken);
        return status;
    }

    public async Task<OrderPayInfoModel?> GetOrderPaymentInfo(string orderId, bool isWaitPay, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderId))
        {
            return null;
        }

        var orderStatus = new[] { OrderStatus.WaitPay, OrderStatus.Paid };

        var query = db.Orders.AsNoTrackingWithIdentityResolution()
            .Where(a => a.Id == orderId);

        if (isWaitPay)
            query = query.Where(x => x.Status == OrderStatus.WaitPay);
        else
            query = query.Where(x => orderStatus.Contains(x.Status));

        var orderInfo = await query
            .Select(ProjectToMapper.OrderPayInfoModelExpr)
            .SingleOrDefaultAsync(cancellationToken);

        return orderInfo;
    }

    public async Task<PagedModel<OrderItemInfoModel>> QueryUserOrderListAsync(
#if !USE_NUM_UID
        Guid userId,
#else
        long userId,
#endif
        long? orderNumber,
        OrderStatus[]? status,
        DateTimeOffset?[]? paymentTime,
        int? businessType,
        string? note,
        DateTimeOffset?[]? createTime,
        int current,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        IQueryable<Order> query = db.Orders
            .AsNoTrackingWithIdentityResolution()
            .Where(x => x.UserId == userId);

        if (status is { Length: > 0 })
        {
            query = query.Where(x => status.Contains(x.Status));
        }
        if (businessType.HasValue)
        {
            query = query.Where(x => x.BusinessTypeId == businessType.Value);
        }

        if (orderNumber.HasValue)
        {
            var orderNumberStr = orderNumber.Value.ToString();
            query = query.Where(x => x.Id.Contains(orderNumberStr));
        }
        if (!string.IsNullOrEmpty(note)) query = query.Where(x => x.Note!.Contains(note));

        if (paymentTime != null && paymentTime.Length == 2)
        {
            if (paymentTime[0].HasValue)
                query = query.Where(x => x.PaymentTime >= paymentTime[0]);
            if (paymentTime[1].HasValue)
                query = query.Where(x => x.PaymentTime < paymentTime[1]);
        }
        if (createTime != null && createTime.Length == 2)
        {
            if (createTime[0].HasValue)
                query = query.Where(x => x.CreateTime >= createTime[0]);
            if (createTime[1].HasValue)
                query = query.Where(x => x.CreateTime < createTime[1]);
        }

        var r = await (from order in query
                       join businessOrder in db.Set<MembershipBusinessOrder>().AsNoTracking()
                           on order.BusinessOrderId equals businessOrder.Id into businessOrders
                       from businessOrder in businessOrders.DefaultIfEmpty()
                       orderby order.CreateTime descending, order.Id
                       select new OrderItemInfoModel
                       {
                           Id = order.Id,
                           OrderNumber = order.Id,
                           Status = order.Status,
                           Timeout = order.Timeout,
                           PaymentTime = order.PaymentTime,
                           BusinessType = order.BusinessTypeId,
                           Promotions = businessOrder != null ? businessOrder.PromotionFlags : OrderPromotionFlags.None,
                           AmountReceivable = order.AmountReceivable,
                           Note = order.Note,
                           CreateTime = order.CreateTime,
                       })
            .PagingAsync(current, pageSize, cancellationToken);
        return r;
    }

    public async Task<int> ProcessTimeoutOrderStatus()
    {
        // 把处于“待支付”状态且已超时的订单置为“已过期”状态
        var query = db.Orders
            .Where(x => x.Status == OrderStatus.WaitPay && x.Timeout <= DateTimeOffset.UtcNow);

        var r = await query.ExecuteUpdateAsync(x => x.SetProperty(e => e.Status, e => OrderStatus.Expired));
        return r;
    }

    public async Task<(ExternalLoginChannel Channel, string? NickName)[]> GetExternalAccountInfoAsync(
        string orderNumber,
        string paymentNumber,
        CancellationToken cancellationToken = default)
    {
        var result = await db.Orders
            .Where(o => o.Id == orderNumber && o.PaymentCompositions!.Any(p => p.PaymentNumber == paymentNumber))
            .SelectMany(o => o.User!.ExternalAccounts!)
            .Select(a => new { a.NickName, a.Type })
            .OrderBy(a => a.Type)
            .Select(static x => new
            {
                x.Type,
                x.NickName,
            })
            .ToArrayAsync(cancellationToken);

        return [.. result.Select(a => (a.Type, a.NickName))];
    }

    public async Task<int> GetUserOrderCountAsync(
#if !USE_NUM_UID
        Guid userId,
#else
        long userId,
#endif
        OrderStatus[]? status,
        int? businessType,
        CancellationToken cancellationToken = default)
    {
        var query = db.Orders.AsNoTrackingWithIdentityResolution()
            .Where(x => x.UserId == userId);

        if (businessType.HasValue)
            query = query.Where(x => x.BusinessTypeId == businessType.Value);

        if (status is { Length: > 0 })
            query = query.Where(x => status.Contains(x.Status));

        var r = await query.CountAsync(cancellationToken);
        return r;
    }

    public async Task<int?> GetBusinessTypeIdByOrderNumberAsync(string orderNumber, CancellationToken cancellationToken = default)
    {
        var query = db.Orders.AsNoTrackingWithIdentityResolution()
              .Where(x => x.Id == orderNumber)
              .Select(x => x.BusinessTypeId);

        var r = await query.FirstOrDefaultAsync(cancellationToken);
        return r;
    }

    public async Task CompleteOrderAsync(string orderNumber)
    {
        var r = await Entity.Where(a => a.Id == orderNumber && a.Status == OrderStatus.Paid)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, OrderStatus.Completed));
        if (r <= 0)
        {
            throw new ApplicationException("完成订单失败，该订单不是已付款状态");
        }
    }
}

partial class OrderRepository<TDbContext>
{
    public async Task<PagedModelEx<OrderTableItem, decimal>> QueryAsync(
        string? id = null,
        string? orderNumber = null,
        OrderType? type = null,
        DevicePlatform2? source = null,
        OrderStatus[]? status = null,
#if !USE_NUM_UID
        Guid? userId = null,
#else
        long? userId = null,
#endif
        int? businessType = null,
        string? note = null,
        DateTimeOffset?[]? paymentTime = null,
        PaymentType? paymentType = null,
        DateTimeOffset?[]? createTime = null,
        Guid? agreementId = null,
        string? orderBy = null,
        bool? desc = null,
        int current = IPagedModel.DefaultCurrent,
        int pageSize = IPagedModel.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var mapper = serviceProvider.GetRequiredService<IMapper>();
        IQueryable<Order> query = db.Orders
            .AsNoTrackingWithIdentityResolution();

        if (!string.IsNullOrWhiteSpace(id))
            query = query.Where(x => x.Id == id);
        else if (!string.IsNullOrEmpty(orderNumber))
            query = query.Where(x => x.Id.Contains(orderNumber));

        if (type.HasValue)
            query = query.Where(x => x.Type == type.Value);
        if (source.HasValue)
            query = query.Where(x => x.Source == source.Value);
        if (status is { Length: > 0 })
            query = query.Where(x => status.Contains(x.Status));
        if (businessType.HasValue)
            query = query.Where(x => x.BusinessTypeId == businessType.Value);
        if (paymentType.HasValue)
            query = query.Where(x => x.PaymentType == paymentType.Value);

        if (userId.HasValue)
            query = query.Where(x => x.UserId == userId.Value);
        if (!string.IsNullOrEmpty(note))
            query = query.Where(x => x.Note!.Contains(note));
        if (agreementId.HasValue)
            query = query.Where(x => x.MerchantDeductionAgreementId == agreementId.Value);

        if (paymentTime != null && paymentTime.Length == 2)
        {
            if (paymentTime[0].HasValue)
                query = query.Where(x => x.PaymentTime >= paymentTime[0]);
            if (paymentTime[1].HasValue)
                query = query.Where(x => x.PaymentTime < paymentTime[1]);
        }
        if (createTime != null && createTime.Length == 2)
        {
            if (createTime[0].HasValue)
                query = query.Where(x => x.CreateTime >= createTime[0]);
            if (createTime[1].HasValue)
                query = query.Where(x => x.CreateTime < createTime[1]);
        }
        if (!string.IsNullOrEmpty(orderBy))
        {
            query = query.OrderByPropertyName(orderBy, desc);
        }
        else
        {
            query = query.OrderByDescending(x => x.CreateTime).ThenBy(x => x.Id);
        }

        var totalAmountReceived = await query
            .Where(a => a.Status == OrderStatus.Paid || a.Status == OrderStatus.Completed)
            .SumAsync(a => a.AmountReceived, cancellationToken);
        var r = await query.ProjectTo<OrderTableItem>(mapper.ConfigurationProvider)
            .PagingAsync<OrderTableItem, PagedModelEx<OrderTableItem, decimal>>(current, pageSize, cancellationToken);
        r.ExData = totalAmountReceived;
        return r;
    }
}

file static class ProjectToMapper
{
    internal static readonly Expression<Func<Order, OrderDetailModel>> OrderDetailModelExpr = it => new()
    {
        Id = it.Id,
        OrderNumber = it.Id,
        Type = it.Type,
        Source = it.Source,
        Timeout = it.Timeout,
        Status = it.Status,
        UserId = it.UserId,
        AmountReceivable = it.AmountReceivable,
        AmountReceived = it.AmountReceived,
        PaymentTime = it.PaymentTime,
        BusinessType = it.BusinessTypeId,
        //BusinessId = it.bu
        Note = it.Note,
        CreateTime = it.CreateTime,
    };

    internal static readonly Expression<Func<Order, OrderPayInfoModel>> OrderPayInfoModelExpr = it => new()
    {
        Id = it.Id,
        OrderNumber = it.Id,
        Timeout = it.Timeout,
        AmountReceivable = it.AmountReceivable,
        BusinessType = it.BusinessTypeId,
        Note = it.Note,
        Status = it.Status,
        CreateTime = it.CreateTime,
    };
}