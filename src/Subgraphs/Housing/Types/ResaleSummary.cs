namespace Housing.Types;

public sealed record ResaleSummary(
    float MedianPrice,
    float AveragePrice,
    int TransactionCount,
    float AveragePricePerSqm,
    string MostCommonFlatType,
    PriceRange PriceRange);
