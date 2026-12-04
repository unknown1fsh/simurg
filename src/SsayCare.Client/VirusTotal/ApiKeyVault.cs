using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace SsayCare.Client.VirusTotal;

/// <summary>Kullanıcının VirusTotal API anahtarı. Anahtar yalnızca bu kullanıcı hesabıyla çözülebilir; log'a yazılmaz.</summary>
public interface IApiKeyVault
{
    bool HasKey { get; }

    string? Read();

    void Save(string apiKey);

    void Clear();
}

/// <summary>
/// DPAPI (CurrentUser) ile şifreli dosya (ADR-0020 §6). <c>settings.json</c>'dan ayrıdır: ayar dosyası düz JSON'dur.
/// DPAPI doğrudan çağrılır; <c>ProtectedData</c> paketi tek bir çağrı için bağımlılık eklerdi.
/// </summary>
public sealed partial class DpapiApiKeyVault(string path) : IApiKeyVault
{
    private const uint UiForbidden = 0x1;

    /// <summary>Başka bir uygulamanın aynı kullanıcı adına şifrelediği veriyle karışmasın diye ek entropi.</summary>
    private static readonly byte[] Entropy = "SsayCare.VirusTotal.v1"u8.ToArray();

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SsayCare", "virustotal.key");

    public bool HasKey => File.Exists(path);

    public static bool IsValidFormat(string? apiKey) => apiKey is not null && KeyFormat().IsMatch(apiKey);

    public string? Read()
    {
        try
        {
            var plain = Transform(File.ReadAllBytes(path), encrypt: false);
            var key = plain is null ? null : Encoding.ASCII.GetString(plain);
            return IsValidFormat(key) ? key : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(string apiKey)
    {
        if (!IsValidFormat(apiKey))
        {
            throw new ArgumentException("A VirusTotal API key is 64 hexadecimal characters.", nameof(apiKey));
        }

        var cipher = Transform(Encoding.ASCII.GetBytes(apiKey), encrypt: true) ?? throw new InvalidOperationException("DPAPI could not protect the key.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, cipher);
        File.Move(temp, path, overwrite: true);
    }

    public void Clear() => File.Delete(path);

    private static unsafe byte[]? Transform(byte[] data, bool encrypt)
    {
        fixed (byte* input = data)
        fixed (byte* entropy = Entropy)
        {
            var inBlob = new DataBlob { Size = (uint)data.Length, Data = input };
            var entropyBlob = new DataBlob { Size = (uint)Entropy.Length, Data = entropy };
            DataBlob outBlob = default;
            var ok = encrypt
                ? CryptProtectData(ref inBlob, null, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref outBlob);
            if (!ok)
            {
                return null;
            }

            try
            {
                return new ReadOnlySpan<byte>(outBlob.Data, (int)outBlob.Size).ToArray();
            }
            finally
            {
                new Span<byte>(outBlob.Data, (int)outBlob.Size).Clear();
                LocalFree((IntPtr)outBlob.Data);
            }
        }
    }

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex KeyFormat();

    [LibraryImport("crypt32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, uint flags, ref DataBlob dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, uint flags, ref DataBlob dataOut);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr memory);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct DataBlob
    {
        public uint Size;
        public byte* Data;
    }
}
