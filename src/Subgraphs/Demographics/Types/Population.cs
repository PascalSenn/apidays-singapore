namespace Demographics.Types;

public sealed record Population(int Total, int Chinese, int Malay, int Indian, int Others, int Male, int Female)
{
    public string DensityDescription => Total switch
    {
        >= 200000 => "High density",
        >= 100000 => "Medium density",
        _ => "Low density"
    };
}
