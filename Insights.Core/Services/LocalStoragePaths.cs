using System.Security.Cryptography;
using System.Text;

namespace vs_copilot_insights.Services;

internal static class LocalStoragePaths
{
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vs-copilot-insights");

    public static string ForHost(string directory, string fileName, string hostname) => hostname == "github.com"
        ? Path.Combine(directory, fileName)
        : Path.Combine(directory, "hosts", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hostname))), fileName);
}
