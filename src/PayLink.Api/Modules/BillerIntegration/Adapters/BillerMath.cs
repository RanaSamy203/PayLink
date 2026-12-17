namespace PayLink.Api.Modules.BillerIntegration.Adapters;

public static class BillerMath
{
    public static long ToPiasters(decimal pounds) =>
        checked((long)decimal.Round(pounds * 100m, 0, MidpointRounding.AwayFromZero));

    public static decimal FromPiasters(long piasters) =>
        decimal.Divide(piasters, 100m);
}
