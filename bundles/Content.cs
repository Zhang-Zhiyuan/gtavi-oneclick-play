namespace LarpRuntimeBundles;

// The game worker does not load this assembly. Only installation opens the original ZIP.
public static class Content
{
#if LARP_OFFLINE
    public const bool Included = true;
#else
    public const bool Included = false;
#endif
    public static System.IO.Stream? Open(string asset) => typeof(Content).Assembly.GetManifestResourceStream(asset);
}
