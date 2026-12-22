using System.Security.Cryptography;

namespace RAC.Infrastructure;

/// <summary>
/// Shared local ciphertext I/O for Windows DPAPI envelopes. No credentials or
/// paths are logged. Attribute checks are not atomic against filesystem races;
/// a trusted directory and restrictive ACLs remain mandatory for deployment.
/// </summary>
internal static class RacLocalCredentialFile
{
    internal const int MaxEncryptedBytes = 64 * 1024;

    public static string Normalize(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (FileFailure(ex))
        { throw new InvalidOperationException("Credential storage path is invalid."); }
    }

    public static bool IsConfigured(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return Inspect(path) && new FileInfo(path).Length is >= 1 and <= MaxEncryptedBytes; }
        catch (InvalidOperationException) { return false; }
        catch (Exception ex) when(FileFailure(ex)) { return false; }
    }

    public static byte[] Read(string path)
    {
        byte[]? encrypted=null;
        var returned=false;
        try
        {
            if (!Inspect(path)) throw new InvalidOperationException("Credential envelope is not configured.");
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            var length=stream.Length;
            if (length is < 1 or > MaxEncryptedBytes)
                throw new InvalidOperationException("Invalid encrypted credential payload.");
            encrypted=new byte[(int)length];
            stream.ReadExactly(encrypted);
            if (stream.ReadByte()!=-1)
                throw new InvalidOperationException("Encrypted credential payload changed while reading.");
            returned=true;
            return encrypted;
        }
        catch (Exception ex) when(FileFailure(ex))
        { throw new InvalidOperationException("Credential envelope could not be read."); }
        finally { if (!returned && encrypted is not null) CryptographicOperations.ZeroMemory(encrypted); }
    }

    public static void Write(string path,ReadOnlySpan<byte> encrypted)
    {
        if (encrypted.Length is < 1 or > MaxEncryptedBytes)
            throw new InvalidOperationException("Invalid encrypted credential payload.");
        try
        {
            Inspect(path); // Before creating any directory; missing path is allowed.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Inspect(path);
            var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            var ownsTemporary=false;
            try
            {
                Inspect(temporary);
                using (var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    ownsTemporary=true;
                    stream.Write(encrypted);
                    stream.Flush(flushToDisk:true);
                }
                if (!Inspect(temporary))
                    throw new InvalidOperationException("Credential temporary envelope is missing.");
                Inspect(path);
                File.Move(temporary,path,overwrite:true);
                ownsTemporary=false;
            }
            finally
            {
                if (ownsTemporary && Inspect(temporary)) File.Delete(temporary);
            }
        }
        catch (Exception ex) when(FileFailure(ex))
        { throw new InvalidOperationException("Credential envelope could not be written."); }
    }

    public static void Delete(string path)
    {
        try { if (Inspect(path)) File.Delete(path); }
        catch (Exception ex) when(FileFailure(ex))
        { throw new InvalidOperationException("Credential envelope could not be deleted."); }
    }

    // Walk top-down from the root. Never probe a descendant until all existing
    // ancestors are checked. UNC/device paths and named streams are not envelopes.
    private static bool Inspect(string path)
    {
        var root=Path.GetPathRoot(path);
        if (root is not {Length:3} || root[1]!=':' || root[2]!=Path.DirectorySeparatorChar ||
            root[0] is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z'))
            throw new InvalidOperationException("Credential storage requires a local drive path.");
        var current=root;
        var attributes=ReadSafeAttributes(current);
        if (attributes is null)
            throw new InvalidOperationException("Credential storage drive is unavailable.");
        foreach(var component in path[root.Length..].Split(
            [Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar],StringSplitOptions.RemoveEmptyEntries))
        {
            if (component.Contains(':') || (attributes.Value & FileAttributes.Directory)==0)
                throw new InvalidOperationException("Credential storage ancestor is invalid.");
            current=Path.Combine(current,component);
            attributes=ReadSafeAttributes(current);
            if (attributes is null)return false;
        }
        if ((attributes.Value & FileAttributes.Directory)!=0)
            throw new InvalidOperationException("Credential envelope path is not a file.");
        return true;
    }

    private static FileAttributes? ReadSafeAttributes(string path)
    {
        FileAttributes attributes;
        try { attributes=File.GetAttributes(path); }
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        if ((attributes & (FileAttributes.ReparsePoint|FileAttributes.Device))!=0)
            throw new InvalidOperationException("Credential storage path must not contain a reparse point or device.");
        return attributes;
    }

    private static bool FileFailure(Exception ex)=>ex is IOException or UnauthorizedAccessException or
        ArgumentException or NotSupportedException or System.Security.SecurityException;
}
