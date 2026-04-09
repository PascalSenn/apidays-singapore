namespace Education.Types;

[QueryType]
public static partial class AreaQueries
{
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
