namespace Portal.Core;

/// <summary>Compile-time build flavor: Store/default vs Personal (non-Store, -p:PersonalBuild=true).</summary>
public static class BuildFlavor
{
#if PERSONAL_BUILD
    public static bool IsPersonalBuild => true;
    public static string Channel => "personal";
#else
    public static bool IsPersonalBuild => false;
    public static string Channel => "store";
#endif
}
