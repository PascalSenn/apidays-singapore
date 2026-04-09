namespace Housing.Types;

public sealed record Area(string Name)
{
    public ResaleSummary? GetResaleSummary(Services.HousingDataStore store)
        => store.GetResaleSummary(Name);

    public IReadOnlyList<ResaleTransaction> GetRecentTransactions(Services.HousingDataStore store, int limit = 10)
        => store.GetRecentTransactions(Name, limit);
}
