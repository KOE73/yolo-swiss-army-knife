using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Ysak.Datasets;

internal sealed class ObjectStore(string root, string staging)
{
    private readonly Dictionary<string, int> linkShards = new(StringComparer.Ordinal);
    public static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));

    public static string HashFile(string path)
    {
        using var file = File.OpenRead(path);
        return Hash(file);
    }

    public string Put(Stream source, string? expected = null)
    {
        string temporary = Path.Combine(staging, Guid.NewGuid().ToString("N"));
        try
        {
            using (var output = File.Create(temporary)) source.CopyTo(output);
            string hash = HashFile(temporary);
            if (expected != null && expected != hash) throw new IOException("Input changed during dataset assembly.");
            string path = ObjectPath(hash);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path)) Verify(hash);
            else File.Move(temporary, path);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            return hash;
        }
        finally { File.Delete(temporary); }
    }

    private string ObjectPath(string hash)
    {
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("Invalid dataset object hash.");
        return DatasetBuilder.Inside(root, Path.Combine(hash[..2], hash));
    }

    public void Verify(string hash)
    {
        if (HashFile(ObjectPath(hash)) != hash) throw new InvalidDataException($"Changed dataset object {hash}.");
    }

    public void Link(string hash, string destination)
    {
        string original = ObjectPath(hash);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        int shard = linkShards.GetValueOrDefault(hash);
        while (true)
        {
            // Repeated annotations (especially empty labels) can reach NTFS' per-file link limit.
            string source = shard == 0 ? original : original + "." + shard.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (shard > 0 && linkShards.GetValueOrDefault(hash) != shard)
            {
                if (File.Exists(source))
                {
                    if (HashFile(source) != hash) throw new InvalidDataException($"Changed dataset object {source}.");
                }
                else
                {
                    string temporary = Path.Combine(staging, Guid.NewGuid().ToString("N"));
                    File.Copy(original, temporary);
                    File.Move(temporary, source);
                }
            }
            bool success = OperatingSystem.IsWindows()
                ? CreateHardLink(destination, source, IntPtr.Zero)
                : LinkUnix(source, destination) == 0;
            if (success)
            {
                linkShards[hash] = shard;
                return;
            }
            int error = Marshal.GetLastPInvokeError();
            if (error != (OperatingSystem.IsWindows() ? 1142 : 31))
                throw new IOException($"Cannot create hard link {destination}", new Win32Exception(error));
            shard++;
        }
    }

    public void DiscardStaging()
    {
        if (!Directory.Exists(staging)) return;
        // Windows shares the read-only attribute across all hard links to an object.
        // Delete the temporary directory entry without clearing protection on other versions.
        if (OperatingSystem.IsWindows())
            foreach (string path in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
                {
                    using var handle = CreateFile(path, 0x10000, FileShare.ReadWrite | FileShare.Delete,
                        IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
                    uint disposition = 1 | 2 | 16; // DELETE | POSIX_SEMANTICS | IGNORE_READONLY_ATTRIBUTE
                    if (handle.IsInvalid || !SetFileInformationByHandle(handle, 21, ref disposition, sizeof(uint)))
                        throw new IOException($"Cannot remove staging link {path}", new Win32Exception(Marshal.GetLastPInvokeError()));
                }
        Directory.Delete(staging, true);
    }

    [DllImport("Kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("Kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref uint info, uint size);

    [DllImport("Kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string name, string existing, IntPtr security);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int LinkUnix(string existing, string name);
}
