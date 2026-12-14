using System.IO;
using System.Security.Cryptography;

namespace CouchbaseInsight.Services;

internal static class ProjectArchiveEncryption
{
    // Version 1: magic, salt, CBC IV, HMAC-SHA256 tag, ciphertext. The tag authenticates the
    // whole header (except itself) and all ciphertext. Check it before opening the decryptor.
    private static ReadOnlySpan<byte> Magic => "CBIPRJ\u0001\0"u8;
    private const int SaltSize = 16;
    private const int BlockSize = 16;
    private const int KeySize = 32;
    private const int TagSize = 32;
    private const int Iterations = 600_000;
    private static int HeaderSize => Magic.Length + SaltSize + BlockSize;

    internal static void Write(FileStream file, string password, Action<Stream> write)
    {
        var header = new byte[HeaderSize];
        Magic.CopyTo(header);
        RandomNumberGenerator.Fill(header.AsSpan(Magic.Length));
        file.Write(header);
        file.Write(new byte[TagSize]);

        var keys = DeriveKeys(password, header);
        try
        {
            using var aes = CreateCipher(header, keys);
            using (var cipher = new CryptoStream(file, aes.CreateEncryptor(), CryptoStreamMode.Write, leaveOpen: true))
                write(cipher);

            file.Position = HeaderSize + TagSize;
            var tag = Authenticate(file, header, keys);
            file.Position = HeaderSize;
            file.Write(tag);
        }
        finally { CryptographicOperations.ZeroMemory(keys); }
    }

    internal static T Read<T>(FileStream file, string password, Func<Stream, T> read)
    {
        var dataStart = HeaderSize + TagSize;
        var cipherSize = file.Length - dataStart;
        Span<byte> header = stackalloc byte[HeaderSize];
        if (cipherSize < BlockSize || cipherSize % BlockSize != 0)
            throw new InvalidDataException("The project archive is incomplete or invalid.");
        file.ReadExactly(header);
        if (!header[..Magic.Length].SequenceEqual(Magic))
            throw new InvalidDataException("This project archive format is not supported.");
        Span<byte> tag = stackalloc byte[TagSize];
        file.ReadExactly(tag);

        var keys = DeriveKeys(password, header);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(tag, Authenticate(file, header, keys)))
                throw new InvalidDataException("The password is incorrect or the project archive is damaged.");

            file.Position = dataStart;
            using var aes = CreateCipher(header, keys);
            using var cipher = new CryptoStream(file, aes.CreateDecryptor(), CryptoStreamMode.Read, leaveOpen: true);
            var result = read(cipher);
            if (cipher.ReadByte() != -1) throw new InvalidDataException("The project archive has unexpected data.");
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(keys); }
    }

    private static byte[] DeriveKeys(string password, ReadOnlySpan<byte> header) =>
        Rfc2898DeriveBytes.Pbkdf2(password.AsSpan(), header.Slice(Magic.Length, SaltSize),
            Iterations, HashAlgorithmName.SHA256, KeySize * 2);

    private static Aes CreateCipher(ReadOnlySpan<byte> header, ReadOnlySpan<byte> keys)
    {
        var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        var key = keys[..KeySize].ToArray();
        try { aes.Key = key; }
        finally { CryptographicOperations.ZeroMemory(key); }
        aes.IV = header[^BlockSize..].ToArray();
        return aes;
    }

    private static byte[] Authenticate(Stream file, ReadOnlySpan<byte> header, ReadOnlySpan<byte> keys)
    {
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, keys[KeySize..]);
        mac.AppendData(header);
        var buffer = new byte[128 * 1024];
        int count;
        while ((count = file.Read(buffer)) != 0) mac.AppendData(buffer.AsSpan(0, count));
        return mac.GetHashAndReset();
    }
}
