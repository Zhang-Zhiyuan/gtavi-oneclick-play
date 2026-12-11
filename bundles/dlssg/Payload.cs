namespace CommunityDlssgBundle;

public static class Payload
{
    public static System.IO.Stream? Open(string digest) => typeof(Payload).Assembly.GetManifestResourceStream("dlssg-" + digest);
}
