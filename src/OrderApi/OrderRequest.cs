namespace OrderApi;

public record OrderRequest(string? OrderId, string CustomerId, decimal Amount);
