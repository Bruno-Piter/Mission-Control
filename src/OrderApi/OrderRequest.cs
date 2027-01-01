namespace OrderApi;

public record OrderRequest(Guid? OrderId, string? CustomerId, decimal Amount, string? PaymentMethod);
