namespace RAC.MasterCli;

// A length snapshot bounds allocation even if a file changes during reading.
internal static class ImprovementBoundedFile
{
    internal const int MaximumBytes = 1_048_576;

    internal static byte[] Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek || stream.Position != 0)
            throw new ArgumentException("Leitura requer stream completo, legivel e posicionavel.", nameof(stream));
        var length = stream.Length;
        if (length is < 1 or > MaximumBytes)
            throw new InvalidDataException("Arquivo deve ter entre 1 byte e 1 MiB.");
        var bytes = new byte[(int)length];
        try { stream.ReadExactly(bytes); }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("Arquivo mudou durante a leitura.", exception);
        }
        if (stream.ReadByte() != -1 || stream.Length != length)
            throw new InvalidDataException("Arquivo mudou durante a leitura.");
        return bytes;
    }
}
