using System.IO.Compression;
using System.Security.Cryptography;

namespace XenonKiln;

internal static class XexToolDownload
{
    const int Limit = 16 * 1024 * 1024;

    public static void Install(HttpClient client, string sdk, string url, string sha256)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var source) || source.Scheme != Uri.UriSchemeHttps || source.UserInfo.Length != 0)
            throw new UserError("Give an HTTPS URL without embedded credentials.");
        if (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
            throw new UserError("--sha256 needs the 64 hexadecimal digits of the download's SHA-256.");

        byte[] data;
        try
        {
            client.MaxResponseContentBufferSize = Limit;
            data = client.GetByteArrayAsync(source).GetAwaiter().GetResult();
        }
        catch (HttpRequestException e) { throw new UserError($"Couldn't download xextool: {e.Message}"); }
        catch (OperationCanceledException) { throw new UserError("The xextool download timed out."); }

        if (data.Length > Limit) throw new UserError("The xextool download exceeds 16 MiB.");
        if (!Convert.ToHexString(SHA256.HashData(data)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw new UserError("The download's SHA-256 doesn't match. Check the URL and hash.");

        // Only the verified executable reaches disk. Rename it in place so failures leave the old copy intact.
        string target = Toolbox.XexTool(sdk);
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                if (data.AsSpan().StartsWith("MZ"u8)) file.Write(data);
                else Extract(data, file);
            }
            Toolbox.CheckXexTool(temp);
            File.Move(temp, target, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    static void Extract(byte[] data, Stream file)
    {
        using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        var entries = zip.Entries.Where(e => e.Name.Equals("xextool.exe", StringComparison.OrdinalIgnoreCase)).ToList();
        if (entries.Count != 1) throw new UserError("The ZIP must contain exactly one xextool.exe.");
        var entry = entries[0];
        if (entry.Length > Limit) throw new UserError("xextool.exe exceeds 16 MiB.");
        using var input = entry.Open();
        var executable = new byte[entry.Length];
        input.ReadExactly(executable);
        if (input.ReadByte() != -1) throw new UserError("The ZIP gives the wrong size for xextool.exe.");
        file.Write(executable);
    }
}
