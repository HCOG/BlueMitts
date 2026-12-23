using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BlueMitts;

sealed record Skin(string Id, string Name, bool Local = false)
{
    internal static readonly Skin[] All = [new("naiwa","长腿奶蛙"), new("cat","英短蓝白"), new("dog","奶油小狗")];
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BlueMitts");
    static readonly string FileName = Path.Combine(Folder, "skin.txt");
    static readonly string Library = Path.Combine(Folder, "packs");
    internal string FilePath => Path.Combine(Library, "pet-" + Id + ".zip");

    internal string RemovalQuestion(Skin current)
    {
        var fallback = Id == current.Id ? $"并切回「{All[0].Name}」" : "";
        return $"删除「{Name}」({Id}) 的本地副本{fallback}？\n导入时选择的源文件会保留。";
    }

    internal void DeleteCopy()
    {
        if (!Local) throw new InvalidOperationException("内置资源不可删除。");
        File.Delete(FilePath);
    }

    internal static IEnumerable<Skin> Available()
    {
        foreach (var skin in All) yield return skin;
        string[] files;
        try { files = Directory.GetFiles(Library, "pet-*.zip"); }
        catch (Exception e) when (Pack.Recoverable(e)) { yield break; }
        foreach (var path in files.Order(StringComparer.Ordinal))
        {
            Skin skin;
            try { skin = Pack.Read(path, metadataOnly:true).Skin; }
            catch (Exception e) when (Pack.Recoverable(e)) { continue; }
            if (path == skin.FilePath) yield return skin;
        }
    }

    internal static (Skin, Atlas) Load()
    {
        try
        {
            var id = File.ReadAllText(FileName).Trim();
            var skin = Available().FirstOrDefault(s => s.Id == id) ?? All[0];
            return (skin, skin.OpenAtlas());
        }
        catch (Exception e) when (Pack.Recoverable(e))
        {
            return (All[0], All[0].OpenAtlas());
        }
    }

    internal Atlas OpenAtlas()
    {
        if (!Local) return new Atlas(Id);
        var pack = Pack.Read(FilePath);
        if (pack.Skin != this) throw new InvalidDataException("资源包已变更，请重新打开宠物资源窗口。");
        return pack.Decode();
    }

    internal void Save()
    {
        Directory.CreateDirectory(Folder);
        var tmp = Path.Combine(Folder, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(tmp, Id);
            File.Move(tmp, FileName, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}

// A pack is data only. Never extract archive paths or follow paths from the manifest.
sealed class Pack
{
    const int MaxJson = 16 * 1024, MaxPng = 16 * 1024 * 1024, MaxZip = 17 * 1024 * 1024;
    const string JsonFile = "manifest.json", ImageFile = "sprites.png";
    readonly byte[] json, png;
    internal Skin Skin { get; }
    readonly int size, frames;
    readonly int[] fps;

    internal static bool Recoverable(Exception e) => e is IOException or UnauthorizedAccessException
        or InvalidDataException or JsonException or ArgumentException or FormatException or OverflowException
        or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException;

    Pack(byte[] json, byte[] png)
    {
        this.json = json;
        this.png = png;
        using var input = new MemoryStream(json);
        using var doc = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 5, AllowDuplicateProperties = false });
        var root = doc.RootElement;
        JsonElement Field(string key, JsonValueKind type)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(key, out var v) || v.ValueKind != type)
                throw new InvalidDataException($"manifest.json 缺少 {key} 或字段类型错误。");
            return v;
        }
        int Number(string key, int min, int max)
        {
            if (!Field(key, JsonValueKind.Number).TryGetInt32(out int n) || n < min || n > max)
                throw new InvalidDataException($"{key} 必须是 {min} 到 {max} 的整数。");
            return n;
        }
        Number("version", 1, 1);
        string id = Field("id", JsonValueKind.String).GetString()!;
        if (!Regex.IsMatch(id, @"\A[a-z][a-z0-9_-]{0,31}\z") || Skin.All.Any(s => s.Id == id))
            throw new InvalidDataException("id 需为 1–32 位小写英文字母、数字、- 或 _，以字母开头。naiwa、cat 和 dog 为内置保留值。");
        string name = Field("name", JsonValueKind.String).GetString()!.Trim();
        if (name.Length is < 1 or > 24 || Regex.IsMatch(name, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"))
            throw new InvalidDataException("name 需为 1–24 个字符，不能包含控制字符或换行。");
        Skin = new Skin(id, name, true);
        size = Number("size", 64, 256);
        frames = Number("frames", 1, 32);
        var actions = Field("actions", JsonValueKind.Array);
        string[] expected = Enum.GetNames<Mood>().Select(n => n.ToLowerInvariant()).ToArray();
        if (!actions.EnumerateArray().Select(a => a.ValueKind == JsonValueKind.String ? a.GetString() : null).SequenceEqual(expected))
            throw new InvalidDataException("actions 必须依次为 " + string.Join(", ", expected) + "。");
        var rates = Field("fps", JsonValueKind.Array);
        fps = rates.EnumerateArray().Select(f => f.ValueKind == JsonValueKind.Number && f.TryGetInt32(out int n) ? n : 0).ToArray();
        if (fps.Length != expected.Length || fps.Any(f => f < 1 || f > 20))
            throw new InvalidDataException("fps 必须包含 10 个 1–20 的整数，每行一个。");
    }

    static byte[] ReadLimit(Stream stream, int max, string name)
    {
        using (stream)
        using (var result = new MemoryStream())
        {
            byte[] buffer = new byte[32768];
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (result.Length + count > max) throw new InvalidDataException($"{name} 超过 {max / 1024} KiB。");
                result.Write(buffer, 0, count);
            }
            return result.ToArray();
        }
    }

    internal static Pack Read(string path, bool metadataOnly = false)
    {
        path = Path.GetFullPath(path);
        if (Directory.Exists(path)) path = Path.Combine(path, JsonFile);
        if (Path.GetFileName(path).Equals(JsonFile, StringComparison.OrdinalIgnoreCase))
        {
            var sheet = Path.Combine(Path.GetDirectoryName(path)!, ImageFile);
            return new Pack(ReadLimit(File.OpenRead(path), MaxJson, JsonFile),
                            ReadLimit(File.OpenRead(sheet), MaxPng, ImageFile));
        }
        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择 ZIP 资源包或资源文件夹内的 manifest.json。");
        using var file = File.OpenRead(path);
        if (file.Length > MaxZip) throw new InvalidDataException("ZIP 不能超过 17 MiB。");
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        var manifest = archive.GetEntry(JsonFile);
        var sheetEntry = archive.GetEntry(ImageFile);
        if (archive.Entries.Count != 2 || manifest == null || sheetEntry == null)
            throw new InvalidDataException("ZIP 根目录必须只有 manifest.json 和 sprites.png。请选中这两个文件一起压缩。");
        if (manifest.Length > MaxJson || sheetEntry.Length > MaxPng)
            throw new InvalidDataException("manifest.json 上限 16 KiB，sprites.png 上限 16 MiB。");
        return new Pack(ReadLimit(manifest.Open(), MaxJson, JsonFile),
                        metadataOnly ? [] : ReadLimit(sheetEntry.Open(), MaxPng, ImageFile));
    }

    static readonly uint[] Crc = Enumerable.Range(0, 256).Select(i => {
        uint v = (uint)i;
        for (int bit = 0; bit < 8; bit++) v = (v >> 1) ^ ((v & 1) == 0 ? 0u : 0xedb88320u);
        return v;
    }).ToArray();

    // WIC may silently fill missing scanlines. Check the container and bounded
    // scanline stream first, and only pass image data (no metadata) to WIC.
    MemoryStream CheckedPng(int width, int height)
    {
        const string broken = "PNG 数据不完整或损坏，请重新导出 sprites.png。";
        if (png[26] != 0 || png[27] != 0 || png[28] != 0)
            throw new InvalidDataException("请导出非隔行扫描的 PNG。");
        var clean = new MemoryStream(png.Length);
        clean.Write(png, 0, 8);
        using var compressed = new MemoryStream();
        int offset = 8;
        while (offset <= png.Length - 12)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset));
            if (length < 0 || length > png.Length - offset - 12) throw new InvalidDataException(broken);
            var type = png.AsSpan(offset+4, 4);
            uint crc = uint.MaxValue;
            foreach (byte b in png.AsSpan(offset+4, length+4)) crc = (crc >> 8) ^ Crc[(byte)(crc ^ b)];
            if (~crc != BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset+8+length)))
                throw new InvalidDataException(broken);
            if (type.SequenceEqual("acTL"u8)) throw new InvalidDataException("请使用静态 PNG 帧图，不支持 APNG。");
            bool data = type.SequenceEqual("IDAT"u8), last = type.SequenceEqual("IEND"u8);
            if (data) compressed.Write(png, offset+8, length);
            if (offset == 8 || data || last) clean.Write(png, offset, length+12);
            else if ((type[0] & 32) == 0 && !type.SequenceEqual("PLTE"u8)) throw new InvalidDataException(broken);
            offset += length+12;
            if (!last) continue;
            if (length != 0 || offset != png.Length || compressed.Length == 0) throw new InvalidDataException(broken);
            compressed.Position = 0;
            using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
            var row = new byte[width * 4 + 1];
            for (int i = 0; i < height; i++)
                if (zlib.ReadAtLeast(row, row.Length, false) != row.Length || row[0] > 4)
                    throw new InvalidDataException(broken);
            if (zlib.ReadByte() != -1) throw new InvalidDataException(broken);
            clean.Position = 0;
            return clean;
        }
        throw new InvalidDataException(broken);
    }

    internal Atlas Decode()
    {
        int width = size * frames, height = size * fps.Length;
        if (png.Length < 45 || !png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})
            || !png.AsSpan(8,8).SequenceEqual("\0\0\0\rIHDR"u8) || png[24] != 8 || png[25] != 6)
            throw new InvalidDataException("sprites.png 需为每通道 8 位的 RGBA PNG。");
        int w = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), h = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        if (w != width || h != height)
            throw new InvalidDataException($"sprites.png 应为 {width} × {height} 像素，实际为 {w} × {h}。");
        using var stream = CheckedPng(width, height);
        return Atlas.FromPng(stream, size, frames, fps);
    }

    internal static Pack Template(Skin skin)
    {
        if (skin.Local) return Read(skin.FilePath);
        using var stream = Atlas.Open(skin.Id + ".json");
        var data = JsonNode.Parse(stream)!.AsObject();
        data["version"] = 1;
        data["id"] = "my-" + skin.Id;
        data["name"] = "自制" + skin.Name;
        return new Pack(JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions {
                            WriteIndented=true, Encoder=System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All) }),
                        ReadLimit(Atlas.Open(skin.Id + ".png"), MaxPng, ImageFile));
    }

    internal void Write(string path, bool overwrite)
    {
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, Path.GetRandomFileName());
        try
        {
            using (var file = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                void Add(string name, byte[] data)
                {
                    using var entry = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
                    entry.Write(data);
                }
                Add(JsonFile, json);
                Add(ImageFile, png);
            }
            File.Move(temp, path, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
