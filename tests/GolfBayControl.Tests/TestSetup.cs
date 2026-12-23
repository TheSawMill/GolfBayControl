using System.Runtime.CompilerServices;

namespace GolfBayControl.Tests;

internal static class TestSetup
{
    /// <summary>Keeps test runs out of the settings and log of an installed copy of the app.</summary>
    [ModuleInitializer]
    internal static void UseTemporaryData() =>
        Environment.SetEnvironmentVariable("GOLFBAY_DATA_DIR", Path.Combine(Path.GetTempPath(), "GolfBayControlTests"));
}