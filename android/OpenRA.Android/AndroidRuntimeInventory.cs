using System.Buffers.Binary;
using System.IO.Compression;
using ArmCrc = System.Runtime.Intrinsics.Arm.Crc32;

namespace OpenRA.Android;

// Android verifies the installed APKs. Their ZIP directories supply trusted names,
// lengths and CRCs for detecting accidental file damage, not authentication.
internal static class AndroidRuntimeInventory
{
    internal readonly record struct Item(string Relative, long Length, uint Crc);
    const string Prefix = "assets/runtime/";
    const int MaximumEntries = 16384;
    const int BufferSize = 128 * 1024;

    internal static List<Item>? Read(string? apk, IList<string>? splits = null, Func<string, Stream>? resolve = null)
    {
        if (string.IsNullOrEmpty(apk) || splits is { Count: > 128 }) return null;
        var items = new Dictionary<string, Item>(StringComparer.Ordinal);
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        void ReadPackage(string path)
        {
            using var input = File.OpenRead(path);
            using var archive = new ZipArchive(input, ZipArchiveMode.Read);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in archive.Entries)
            {
                if (!entry.FullName.StartsWith(Prefix, StringComparison.Ordinal) || entry.FullName.EndsWith('/'))
                    continue;
                var relative = entry.FullName[Prefix.Length..];
                if (!names.Add(relative) || !Allowed(relative))
                    throw new InvalidDataException("Unrecognized runtime inventory.");
                var item = new Item(relative, entry.Length, entry.Crc32);
                if (!items.TryAdd(relative, item) && items[relative] != item)
                    conflicts.Add(relative);
                if (items.Count > MaximumEntries)
                    throw new InvalidDataException("Runtime inventory too large.");
            }
        }

        ReadPackage(apk);
        if (splits != null)
            foreach (var path in splits)
            {
                if (string.IsNullOrEmpty(path)) return null;
                ReadPackage(path);
            }

        if (!HasCore(items.Keys)) return null;
        // Android, not the order of splitSourceDirs, decides which overlay wins.
        if (conflicts.Count > 0)
        {
            if (resolve == null) return null;
            var buffer = new byte[BufferSize];
            foreach (var relative in conflicts)
                items[relative] = FromAsset(relative, resolve, buffer);
        }

        return items.Values.ToList();
    }

    static bool HasCore(ICollection<string> names) => names.Contains("engine/VERSION")
        && names.Contains("mods/ra2/mod.yaml") && names.Contains("global mix database.dat");

    // Only used if no complete ZIP inventory is available. Android's merged asset
    // streams supply the expected bytes. Never trust an existing file by name alone.
    internal static List<Item> ReadMerged(Func<string, string[]?> list, Func<string, Stream> open)
    {
        var items = new List<Item>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var buffer = new byte[BufferSize];
        var pending = new Stack<string>();
        pending.Push("runtime");
        var nodes = 1;
        while (pending.TryPop(out var path))
        {
            var entries = list(path) ?? throw new IOException("Missing runtime tree.");
            if (entries.Length == 0)
            {
                if (path == "runtime") throw new InvalidDataException("Empty runtime tree.");
                var relative = path["runtime/".Length..];
                if (items.Count >= MaximumEntries || !names.Add(relative) || !Allowed(relative))
                    throw new InvalidDataException("Unrecognized runtime asset.");
                items.Add(FromAsset(relative, open, buffer));
                continue;
            }

            foreach (var entry in entries)
            {
                if (++nodes > MaximumEntries * 2 || entry is "" or "." or ".." ||
                    entry.Contains('/') || entry.Contains('\\') || entry.Contains(':') || entry.Contains('\0')
                    || path.Length + entry.Length + 1 > "runtime/".Length + 1024)
                    throw new InvalidDataException("Invalid runtime directory.");
                pending.Push(path + "/" + entry);
            }
        }

        if (!HasCore(names)) throw new InvalidDataException("Missing required runtime asset.");
        return items;
    }

    static Item FromAsset(string relative, Func<string, Stream> open, byte[] buffer)
    {
        using var source = open("runtime/" + relative);
        return Measure(relative, source, buffer);
    }

    internal static bool Allowed(string relative)
    {
        if (!(relative.StartsWith("engine/", StringComparison.Ordinal) ||
              relative.StartsWith("mods/", StringComparison.Ordinal) ||
              relative.StartsWith("licenses/", StringComparison.Ordinal) ||
              relative == "global mix database.dat"))
            return false;
        if (relative.Length > 1024 || relative.Contains('\\') || relative.Contains(':') || relative.Contains('\0'))
            return false;
        foreach (var part in relative.Split('/'))
            if (part is "" or "." or "..") return false;
        return true;
    }

    // Neither an old receipt nor the package upgrade marker can attest to the
    // contents of a file. Every launch checks bytes against today's APK inventory.
    internal static (int Copied, int Skipped) Restore(string root, List<Item> items, Func<string, Stream> open)
    {
        if (items.Count is < 1 or > MaximumEntries || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Invalid runtime inventory or root.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
            if (!Allowed(item.Relative) || !names.Add(item.Relative) || item.Length < 0)
                throw new InvalidDataException("Invalid runtime destination.");
        if (!HasCore(names)) throw new InvalidDataException("Incomplete runtime inventory.");

        var parents = new HashSet<string>(StringComparer.Ordinal) { root };
        var buffer = new byte[BufferSize];
        var copied = 0;
        foreach (var item in items)
        {
            var dest = Path.Combine(root, item.Relative);
            PrepareDirectory(Path.GetDirectoryName(dest)!, parents);
            if (Matches(dest, item, buffer)) continue;
            var temp = dest + ".apk-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var source = open("runtime/" + item.Relative))
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
                {
                    long remaining = item.Length;
                    int count;
                    while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (count > remaining) throw new IOException("Oversized runtime asset.");
                        output.Write(buffer, 0, count);
                        remaining -= count;
                    }
                    if (remaining != 0) throw new IOException("Incomplete runtime asset.");
                }

                // Verify the actual staged file before atomically replacing any
                // previous copy. If verification fails, preserve the old file.
                if (!Matches(temp, item, buffer)) throw new IOException("Corrupt runtime asset.");
                File.Move(temp, dest, true);
                copied++;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        return (copied, items.Count - copied);
    }

    static bool Matches(string path, Item item, byte[] buffer)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return false;
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Invalid runtime destination.");
        if (file.Length != item.Length) return false;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        return Measure(item.Relative, stream, buffer) == item;
    }

    static Item Measure(string relative, Stream input, byte[] buffer)
    {
        long length = 0;
        uint state = uint.MaxValue;
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            state = Append(state, buffer.AsSpan(0, count));
            length = checked(length + count);
        }
        return new Item(relative, length, ~state);
    }

    // ZIP uses IEEE CRC-32. ARM's CRC32C and x86 SSE4.2 use another polynomial.
    // The portable path also handles Android runtimes without ARM intrinsics.
    static readonly uint[] Table = BuildTable();

    static uint[] BuildTable()
    {
        var table = new uint[8 * 256];
        for (var i = 0; i < 256; i++)
        {
            var value = (uint)i;
            for (var bit = 0; bit < 8; bit++)
                value = (value >> 1) ^ ((value & 1) != 0 ? 0xedb88320u : 0u);
            table[i] = value;
        }
        for (var i = 256; i < table.Length; i++)
        {
            var value = table[i - 256];
            table[i] = (value >> 8) ^ table[(byte)value];
        }
        return table;
    }

    internal static uint Append(uint state, ReadOnlySpan<byte> data, bool portable = false)
    {
        if (!portable && ArmCrc.Arm64.IsSupported)
        {
            while (data.Length >= 8)
            {
                state = ArmCrc.Arm64.ComputeCrc32(state, BinaryPrimitives.ReadUInt64LittleEndian(data));
                data = data[8..];
            }
        }
        else
        {
            var table = Table;
            while (data.Length >= 8)
            {
                var low = state ^ BinaryPrimitives.ReadUInt32LittleEndian(data);
                state = table[1792 + (byte)low] ^ table[1536 + (byte)(low >> 8)] ^
                    table[1280 + (byte)(low >> 16)] ^ table[1024 + (byte)(low >> 24)] ^
                    table[768 + data[4]] ^ table[512 + data[5]] ^ table[256 + data[6]] ^ table[data[7]];
                data = data[8..];
            }
        }
        foreach (var value in data)
            state = (state >> 8) ^ Table[(byte)(state ^ value)];
        return state;
    }

    static void PrepareDirectory(string path, HashSet<string> ready)
    {
        if (!ready.Add(path)) return;
        var parent = Path.GetDirectoryName(path) ?? throw new IOException("Invalid runtime root.");
        PrepareDirectory(parent, ready);
        var dir = new DirectoryInfo(path);
        if (!dir.Exists) dir.Create();
        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Invalid runtime directory.");
    }
}
