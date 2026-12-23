namespace CrystalQuartz.AspNetCore
{
    /// <summary>
    /// Exposes platform info the app was build for.
    /// The values should match the TargetFrameworks from csproj file.
    /// </summary>
    public class FrameworkVersion
    {
#if NET10_0_OR_GREATER
        public const string Value = ".NET 10";
#elif NETSTANDARD2_0
        public const string Value = ".NET Standard 2.0";
#else
        public const string Value = ".NET Standard 2.1";
#endif
    }
}