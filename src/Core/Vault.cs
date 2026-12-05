using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace KeeForgeX.Core;

/// <summary>The file changed on disk since it was opened, so saving would discard someone else's edits.</summary>
public sealed class VaultConflictException() : VaultException("The vault file was changed by another app or device since you opened it.");

/// <summary>
/// An open vault. Edits are made directly on the database XML, so anything this app does not model
/// (passkeys, icons, plugin data, unknown elements) is written back untouched.
/// </summary>
public sealed class Vault
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly KdbxFile _file;
    private readonly XDocument _doc;
    private byte[] _composite, _diskKey;
    private byte[]? _diskHash;

    public string Path { get; private set; }
    public bool ReadOnly => _file.ReadOnly;
    public bool Dirty { get; private set; }
    public VaultGroup Root { get; }
    public string Format => $"KDBX {_file.Major}.{_file.Minor}";
    public string Name => Meta.Element("DatabaseName")?.Value is { Length: > 0 } n ? n : System.IO.Path.GetFileNameWithoutExtension(Path);

    private XElement Meta => _doc.Root!.Element("Meta")!;

    private Vault(string path, KdbxFile file, XDocument doc, byte[] composite, byte[]? diskHash)
    {
        (Path, _file, _doc, _composite, _diskKey, _diskHash) = (path, file, doc, composite, composite, diskHash);
        if (doc.Root?.Name != "KeePassFile" || doc.Root.Element("Meta") == null || doc.Root.Element("Root")?.Element("Group") is not { } root)
            throw new VaultException("The vault's contents are damaged.");
        Root = new VaultGroup(this, root);
    }

    // --- Opening and creating ---

    public static Vault Open(string path, string? password, byte[]? keyFile) =>
        Open(path, File.ReadAllBytes(path), KdbxCrypto.CompositeKey(password, keyFile));

    private static Vault Open(string path, byte[] data, byte[] composite)
    {
        var file = KdbxFile.Read(data, kdf => KdbxCrypto.Derive(composite, kdf));
        return new Vault(path, file, Decode(file), composite, SHA256.HashData(data));
    }

    /// <summary>A new, unsaved KDBX 4 vault: AES-256 with Argon2id (64 MiB, 3 passes).</summary>
    public static Vault Create(string path, string? password, byte[]? keyFile, string name)
    {
        if (string.IsNullOrEmpty(password) && keyFile == null) throw new VaultException("Choose a password or a key file.");
        var file = new KdbxFile
        {
            Kdf = new VariantMap().Set("$UUID", KdbxCrypto.Argon2id.ToByteArray(bigEndian: true))
                .Set("I", 3UL).Set("M", 64UL << 20).Set("P", 2u).Set("V", 0x13u),
        };
        var doc = new XDocument(new XElement("KeePassFile",
            new XElement("Meta",
                new XElement("Generator", "KeeForge-X"),
                new XElement("DatabaseName", name),
                new XElement("MemoryProtection",
                    new XElement("ProtectTitle", "False"), new XElement("ProtectUserName", "False"),
                    new XElement("ProtectPassword", "True"), new XElement("ProtectURL", "False"), new XElement("ProtectNotes", "False")),
                new XElement("RecycleBinEnabled", "True"),
                new XElement("RecycleBinUUID", Convert.ToBase64String(new byte[16])),
                new XElement("HistoryMaxItems", "10"),
                new XElement("HistoryMaxSize", "6291456")),
            new XElement("Root")));
        doc.Root!.Element("Root")!.Add(NewGroupElement(name, 48), new XElement("DeletedObjects"));
        return new Vault(path, file, doc, KdbxCrypto.CompositeKey(password, keyFile), null) { Dirty = true };
    }

    // --- Saving ---

    /// <summary>
    /// Saves over the vault file. Refuses if the file changed since it was opened, keeps the previous
    /// version in <paramref name="backupDir"/>, and only replaces it after reading the new data back.
    /// </summary>
    public void Save(string? backupDir = null)
    {
        var current = File.Exists(Path) ? File.ReadAllBytes(Path) : null;
        // A missing file only counts as unchanged for a vault that was never saved.
        if (!(current == null ? _diskHash == null : _diskHash != null && SHA256.HashData(current).AsSpan().SequenceEqual(_diskHash)))
            throw new VaultConflictException();
        var data = Encode();
        if (current != null && backupDir != null) Backup(current, backupDir);
        WriteAtomically(Path, data);
        (_diskHash, _diskKey) = (SHA256.HashData(data), _composite);
        Dirty = false;
    }

    /// <summary>Reads the file again with the key it was last saved with, as another app left it.</summary>
    public Vault Reopen() => Open(Path, File.ReadAllBytes(Path), [.. _diskKey]);

    /// <summary>The next save locks the vault with the new key; backups made earlier keep the old one.</summary>
    public void ChangeKey(string? password, byte[]? keyFile)
    {
        if (string.IsNullOrEmpty(password) && keyFile == null) throw new VaultException("Choose a password or a key file.");
        Changing();
        _composite = KdbxCrypto.CompositeKey(password, keyFile);
        Meta.Set("MasterKeyChanged", Now());
    }

    /// <summary>Writes an encrypted copy elsewhere and leaves this vault's own file and state alone.</summary>
    public void SaveCopy(string path) => WriteAtomically(path, Encode());

    private void Backup(byte[] data, string dir)
    {
        Directory.CreateDirectory(dir);
        // The path hash keeps same-named vaults in different folders apart.
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(Path))))[..8];
        var prefix = $"{System.IO.Path.GetFileNameWithoutExtension(Path)}-{id}-";
        WriteAtomically(System.IO.Path.Combine(dir, $"{prefix}{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.kdbx"), data);
        foreach (var old in Directory.GetFiles(dir, prefix + "*.kdbx").OrderDescending().Skip(10)) File.Delete(old);
    }

    private static void WriteAtomically(string path, byte[] data)
    {
        var exists = File.Exists(path);
        // Update the file a link points to, instead of replacing the link with a copy.
        if (exists) path = File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using (var s = new FileStream(temp, options))
            {
                s.Write(data);
                s.Flush(flushToDisk: true);
            }
            if (exists && !OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private byte[] Encode()
    {
        PruneBinaries();
        Meta.Set("Generator", "KeeForge-X");
        _file.PrepareToWrite();
        var copy = new XDocument(_doc);
        var stream = new InnerStream(_file.InnerStreamId, _file.InnerStreamKey);
        foreach (var el in copy.Descendants().Where(IsProtected))
            el.Value = Convert.ToBase64String(stream.Apply(HoldsBinary(el) ? Convert.FromBase64String(el.Value) : StrictUtf8.GetBytes(el.Value)));

        using var xml = new MemoryStream();
        // Entitize keeps line breaks inside notes exactly as they are, on every platform.
        using (var w = XmlWriter.Create(xml, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
            copy.Save(w);
        _file.Xml = xml.ToArray();

        byte[] transformed = [];
        var data = _file.Write(kdf => transformed = KdbxCrypto.Derive(_composite, kdf));
        if (!XNode.DeepEquals(Decode(KdbxFile.Read(data, _ => transformed)), _doc))
            throw new VaultException("The vault was not saved because the new file failed its read-back check. Your existing file is unchanged.");
        return data;
    }

    private static XDocument Decode(KdbxFile file)
    {
        XDocument doc;
        try { using var s = new MemoryStream(file.Xml); doc = XDocument.Load(s, LoadOptions.PreserveWhitespace); }
        catch (XmlException e) { throw new VaultException("The vault's contents are damaged.", e); }
        var stream = new InnerStream(file.InnerStreamId, file.InnerStreamKey);
        try
        {
            foreach (var el in doc.Descendants().Where(IsProtected))
            {
                var plain = stream.Apply(Convert.FromBase64String(el.Value));
                el.Value = HoldsBinary(el) ? Convert.ToBase64String(plain) : StrictUtf8.GetString(plain);
            }
        }
        catch (Exception e) when (e is FormatException or DecoderFallbackException)
        {
            throw new VaultException("The vault's contents are damaged.", e);
        }
        return doc;
    }

    private static bool IsProtected(XElement el) => string.Equals((string?)el.Attribute("Protected"), "True", StringComparison.OrdinalIgnoreCase);
    private static bool HoldsBinary(XElement el) => el.Name == "Binary" || el.Parent?.Name == "Binary";

    /// <summary>Drops attachments nothing refers to any more, so deleted files do not linger in the vault.</summary>
    private void PruneBinaries()
    {
        var refs = _doc.Descendants("Value").Where(v => v.Parent?.Name == "Binary" && v.Attribute("Ref") != null).ToList();
        if (refs.Any(v => !int.TryParse(v.Attribute("Ref")!.Value, out var i) || i < 0 || i >= _file.Binaries.Count)) return;
        var used = refs.Select(v => (int)v.Attribute("Ref")!).Distinct().Order().ToList();
        foreach (var v in refs) v.SetAttributeValue("Ref", used.IndexOf((int)v.Attribute("Ref")!));
        _file.Binaries = used.Select(i => _file.Binaries[i]).ToList();
    }

    // --- Editing ---

    public VaultEntry AddEntry(VaultGroup group, EntryEdit edit)
    {
        var el = new XElement("Entry", new XElement("UUID", NewUuid()), new XElement("IconID", "0"), NewTimes());
        // Entries come before subgroups in KeePass's own files.
        if (group.Element.Elements("Group").FirstOrDefault() is { } first) first.AddBeforeSelf(el);
        else group.Element.Add(el);
        var entry = new VaultEntry(this, el);
        Apply(entry, edit);
        return entry;
    }

    public void UpdateEntry(VaultEntry entry, EntryEdit edit)
    {
        KeepVersion(entry);
        Apply(entry, edit);
    }

    /// <summary>Brings back an earlier version and keeps the current one in the history.</summary>
    public void Restore(VaultEntry entry, VaultEntry version)
    {
        Changing();
        var old = new XElement(version.Element);
        KeepVersion(entry);
        var history = entry.Element.Element("History")!;
        history.Remove();
        entry.Element.ReplaceNodes(old.Nodes().Where(n => n is not XElement { Name.LocalName: "History" or "UUID" }));
        entry.Element.AddFirst(new XElement("UUID", (string?)version.Element.Element("UUID")));
        entry.Element.Add(history);
        Touch(entry.Element, "LastModificationTime", "LastAccessTime");
    }

    public VaultEntry Duplicate(VaultEntry entry)
    {
        Changing();
        var el = new XElement(entry.Element);
        el.Elements("History").Remove();
        el.Elements("PreviousParentGroup").Remove();
        el.Set("UUID", NewUuid());
        entry.Element.AddAfterSelf(el);
        Touch(el, "CreationTime", "LastModificationTime", "LastAccessTime", "LocationChanged");
        return new VaultEntry(this, el);
    }

    public void SetIcon(VaultEntry entry, int icon)
    {
        Changing();
        KeepVersion(entry);
        entry.Element.Set("IconID", icon.ToString());
        entry.Element.Elements("CustomIconUUID").Remove();
        Touch(entry.Element, "LastModificationTime");
    }

    private void KeepVersion(VaultEntry entry)
    {
        Changing();
        var history = entry.Element.Element("History");
        if (history == null) entry.Element.Add(history = new XElement("History"));
        var old = new XElement(entry.Element);
        old.Elements("History").Remove();
        history.Add(old);
        if (int.TryParse(Meta.Element("HistoryMaxItems")?.Value, out var max) && max >= 0)
            while (history.Elements("Entry").Count() > max) history.Elements("Entry").First().Remove();
    }

    private void Apply(VaultEntry entry, EntryEdit edit)
    {
        Changing();
        var el = entry.Element;
        foreach (var gone in el.Elements("String").Where(s => edit.Fields.All(f => f.Name != (string?)s.Element("Key"))).ToList()) gone.Remove();
        foreach (var f in edit.Fields)
        {
            var s = el.Elements("String").FirstOrDefault(x => (string?)x.Element("Key") == f.Name);
            if (s == null)
            {
                s = new XElement("String", new XElement("Key", f.Name), new XElement("Value"));
                Insert(el, s);
            }
            var value = s.Element("Value");
            if (value == null) s.Add(value = new XElement("Value"));
            value.Value = Clean(f.Value, f.Protected);
            value.SetAttributeValue("Protected", f.Protected ? "True" : null);
        }
        foreach (var gone in el.Elements("Binary").Where(b => edit.RemoveAttachments.Contains((string?)b.Element("Key") ?? "")).ToList()) gone.Remove();
        foreach (var (name, data) in edit.AddAttachments)
        {
            el.Elements("Binary").Where(b => (string?)b.Element("Key") == name).Remove();
            byte[] item = [1, .. data];
            var index = _file.Binaries.FindIndex(b => b.AsSpan().SequenceEqual(item));
            if (index < 0) { _file.Binaries.Add(item); index = _file.Binaries.Count - 1; }
            Insert(el, new XElement("Binary", new XElement("Key", name), new XElement("Value", new XAttribute("Ref", index))));
        }
        if (edit.Tags is { } tags)
        {
            if (el.Element("Tags") == null) Insert(el, new XElement("Tags"));
            el.Set("Tags", Clean(string.Join(';', tags), false));
        }
        Touch(el, "LastModificationTime", "LastAccessTime");
        if (edit.Expiry is { } expiry)
        {
            el.Element("Times")!.Set("Expires", expiry.On ? "True" : "False");
            if (expiry.On) el.Element("Times")!.Set("ExpiryTime", Stamp(expiry.At));
        }
    }

    /// <summary>Unprotected text is stored as XML, which cannot hold control characters.</summary>
    private static string Clean(string value, bool isProtected) =>
        isProtected || value.All(XmlConvert.IsXmlChar) ? value
            : string.Concat(value.EnumerateRunes().Where(r => r.Value > 0xFFFF || XmlConvert.IsXmlChar((char)r.Value)));

    private static void Insert(XElement entry, XElement child)
    {
        if (entry.Elements().FirstOrDefault(e => e.Name == "AutoType" || e.Name == "History") is { } before) before.AddBeforeSelf(child);
        else entry.Add(child);
    }

    public VaultGroup AddGroup(VaultGroup parent, string name)
    {
        Changing();
        var el = NewGroupElement(name, 48);
        parent.Element.Add(el);
        return new VaultGroup(this, el);
    }

    public void RenameGroup(VaultGroup group, string name)
    {
        Changing();
        group.Element.Set("Name", Clean(name, false));
        Touch(group.Element, "LastModificationTime");
    }

    public void Move(VaultItem item, VaultGroup target)
    {
        if (item.Element == Root.Element || target.Element.AncestorsAndSelf().Contains(item.Element)) throw new VaultException("A group cannot move into itself.");
        Move(item.Element, target.Element);
    }

    /// <summary>The group a deleted item came from, when the vault recorded it and it still exists.</summary>
    public VaultGroup? PreviousGroup(VaultItem item)
    {
        var id = (string?)item.Element.Element("PreviousParentGroup");
        var el = string.IsNullOrEmpty(id) ? null : Root.Element.DescendantsAndSelf("Group").FirstOrDefault(g => (string?)g.Element("UUID") == id);
        return el == null || InBin(new VaultGroup(this, el)) ? null : new VaultGroup(this, el);
    }

    /// <summary>The same entry or group by its ID, also after the file was read again.</summary>
    public VaultEntry Entry(string id) => Root.AllEntries.FirstOrDefault(e => e.Id == id) ?? throw new VaultException("That entry is no longer in the vault.");
    public VaultGroup Group(string id) => Root.AllGroups.FirstOrDefault(g => g.Id == id) ?? throw new VaultException("That group is no longer in the vault.");

    public bool InBin(VaultItem item) => RecycleBin() is { } bin && item.Element.AncestorsAndSelf().Contains(bin.Element);

    private void Move(XElement item, XElement target)
    {
        Changing();
        var from = item.Parent!;
        item.Remove();
        if (item.Name == "Entry" && target.Elements("Group").FirstOrDefault() is { } first) first.AddBeforeSelf(item);
        else target.Add(item);
        // KDBX 4.1 only; a 4.0 reader may reject the element.
        if (_file.Minor >= 1) item.Set("PreviousParentGroup", (string?)from.Element("UUID") ?? "");
        Touch(item, "LocationChanged");
    }

    /// <summary>Moves to the Recycle Bin, or deletes for good if it is already there or the vault has no bin.</summary>
    public void Delete(VaultItem item)
    {
        if (item.Element == Root.Element) throw new VaultException("The top-level group cannot be deleted.");
        if (!DeletesPermanently(item)) { Move(item.Element, (RecycleBin() ?? CreateRecycleBin()).Element); return; }
        Changing();
        var root = _doc.Root!.Element("Root")!;
        var deleted = root.Element("DeletedObjects");
        if (deleted == null) root.Add(deleted = new XElement("DeletedObjects"));
        foreach (var el in item.Element.DescendantsAndSelf().Where(e => e.Name == "Group" || e.Name == "Entry" && e.Parent!.Name != "History"))
            deleted.Add(new XElement("DeletedObject", new XElement("UUID", (string?)el.Element("UUID")), new XElement("DeletionTime", Now())));
        item.Element.Remove();
    }

    public bool DeletesPermanently(VaultItem item)
    {
        if (string.Equals(Meta.Element("RecycleBinEnabled")?.Value, "False", StringComparison.OrdinalIgnoreCase)) return true;
        // Deleting a group that contains the bin cannot move it into itself.
        return RecycleBin() is { } bin && (item.Element.AncestorsAndSelf().Contains(bin.Element) || bin.Element.Ancestors().Contains(item.Element));
    }

    public VaultGroup? RecycleBin()
    {
        var id = Meta.Element("RecycleBinUUID")?.Value;
        return string.IsNullOrEmpty(id) ? null
            : Root.Element.Descendants("Group").FirstOrDefault(g => (string?)g.Element("UUID") == id) is { } el ? new VaultGroup(this, el) : null;
    }

    private VaultGroup CreateRecycleBin()
    {
        var el = NewGroupElement("Recycle Bin", 43);
        el.Add(new XElement("EnableAutoType", "false"), new XElement("EnableSearching", "false"));
        Root.Element.Add(el);
        Meta.Set("RecycleBinUUID", el.Element("UUID")!.Value);
        Meta.Set("RecycleBinChanged", Now());
        return new VaultGroup(this, el);
    }

    private void Changing()
    {
        if (ReadOnly) throw new VaultException("This vault uses the older KDBX 3.1 format, which KeeForge-X opens read-only.");
        Dirty = true;
    }

    internal byte[] Attachment(XElement value)
    {
        if (value.Attribute("Ref")?.Value is { } id)
        {
            if (!ReadOnly)
                return int.TryParse(id, out var i) && i >= 0 && i < _file.Binaries.Count && _file.Binaries[i].Length > 0
                    ? _file.Binaries[i][1..] : throw new VaultException("This attachment is missing from the vault.");
            value = Meta.Element("Binaries")?.Elements("Binary").FirstOrDefault(b => (string?)b.Attribute("ID") == id)
                ?? throw new VaultException("This attachment is missing from the vault.");
        }
        var data = Convert.FromBase64String(value.Value);
        return string.Equals((string?)value.Attribute("Compressed"), "True", StringComparison.OrdinalIgnoreCase) ? KdbxCrypto.Gunzip(data) : data;
    }

    private static XElement NewGroupElement(string name, int icon) =>
        new("Group", new XElement("UUID", NewUuid()), new XElement("Name", Clean(name, false)), new XElement("IconID", icon), NewTimes());

    private static string NewUuid() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    private static XElement NewTimes()
    {
        var now = Now();
        return new XElement("Times", new XElement("CreationTime", now), new XElement("LastModificationTime", now), new XElement("LastAccessTime", now),
            new XElement("ExpiryTime", now), new XElement("Expires", "False"), new XElement("UsageCount", "0"), new XElement("LocationChanged", now));
    }

    private static void Touch(XElement item, params string[] names)
    {
        var times = item.Element("Times");
        if (times == null) item.Add(times = new XElement("Times"));
        foreach (var n in names) times.Set(n, Now());
    }

    /// <summary>KDBX 4 times: base64 of the seconds since 0001-01-01 UTC.</summary>
    private static string Now() => Stamp(DateTime.UtcNow);
    private static string Stamp(DateTime utc) => Convert.ToBase64String(BitConverter.GetBytes(utc.Ticks / TimeSpan.TicksPerSecond));

    internal byte[]? CustomIcon(string id)
    {
        try { return Meta.Element("CustomIcons")?.Elements("Icon").FirstOrDefault(i => (string?)i.Element("UUID") == id)?.Element("Data")?.Value is { } d ? Convert.FromBase64String(d) : null; }
        catch (FormatException) { return null; }
    }

    /// <summary>Fills in KeePass field references such as {REF:P@I:uuid}. Unknown ones stay as they are.</summary>
    public string Resolve(string text, int depth = 0)
    {
        if (depth > 8 || !text.Contains("{REF:", StringComparison.OrdinalIgnoreCase)) return text;
        return Reference.Replace(text, m =>
        {
            var want = m.Groups[3].Value;
            string Get(VaultEntry e, string code) => code.ToUpperInvariant() switch
            { "T" => e.Title, "U" => e.RawUserName, "P" => e["Password"], "A" => e["URL"], "N" => e["Notes"], _ => e.HexId };
            var hit = Root.AllEntries.FirstOrDefault(e => m.Groups[2].Value.ToUpperInvariant() == "I"
                ? e.HexId.Equals(want, StringComparison.OrdinalIgnoreCase) : Get(e, m.Groups[2].Value).Contains(want, StringComparison.OrdinalIgnoreCase));
            return hit == null ? m.Value : Resolve(Get(hit, m.Groups[1].Value), depth + 1);
        });
    }

    private static readonly Regex Reference = new(@"\{REF:([TUPANI])@([TUPANI]):([^}]+)\}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Wipes the key. The vault cannot be saved afterwards.</summary>
    public void Close()
    {
        CryptographicOperations.ZeroMemory(_composite);
        CryptographicOperations.ZeroMemory(_diskKey);
    }
}

internal static class XmlExtensions
{
    public static void Set(this XElement parent, string name, string value)
    {
        if (parent.Element(name) is { } el) el.Value = value;
        else parent.Add(new XElement(name, value));
    }
}

public abstract class VaultItem(Vault vault, XElement element)
{
    internal XElement Element { get; } = element;
    protected Vault Vault { get; } = vault;
    public string Id => (string?)Element.Element("UUID") ?? "";
    public int Icon => int.TryParse((string?)Element.Element("IconID"), out var i) ? i : 0;
    public byte[]? CustomIcon => (string?)Element.Element("CustomIconUUID") is { Length: > 0 } id ? Vault.CustomIcon(id) : null;
    public DateTime? Created => Time("CreationTime");
    public DateTime? Modified => Time("LastModificationTime");
    public DateTime? Expires => string.Equals((string?)Element.Element("Times")?.Element("Expires"), "True", StringComparison.OrdinalIgnoreCase) ? Time("ExpiryTime") : null;
    public VaultGroup? Parent => Element.Parent is { } p && p.Name == "Group" ? new VaultGroup(Vault, p) : null;
    public override bool Equals(object? o) => o is VaultItem i && i.Element == Element;
    public override int GetHashCode() => Element.GetHashCode();

    /// <summary>Local time. KDBX 4 stores base64 seconds, KDBX 3.1 an ISO date.</summary>
    private DateTime? Time(string name)
    {
        var text = (string?)Element.Element("Times")?.Element(name) ?? "";
        var bytes = new byte[8];
        if (Convert.TryFromBase64String(text, bytes, out var n) && n == 8)
        {
            var seconds = BitConverter.ToInt64(bytes);
            return seconds >= 0 && seconds <= DateTime.MaxValue.Ticks / TimeSpan.TicksPerSecond
                ? new DateTime(seconds * TimeSpan.TicksPerSecond, DateTimeKind.Utc).ToLocalTime() : null;
        }
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? d.ToLocalTime() : null;
    }
}

public sealed class VaultGroup(Vault vault, XElement element) : VaultItem(vault, element)
{
    public string Name => (string?)Element.Element("Name") ?? "";
    public IEnumerable<VaultGroup> Groups => Element.Elements("Group").Select(g => new VaultGroup(Vault, g));
    public IEnumerable<VaultEntry> Entries => Element.Elements("Entry").Select(e => new VaultEntry(Vault, e));
    public IEnumerable<VaultEntry> AllEntries => Entries.Concat(Groups.SelectMany(g => g.AllEntries));
    /// <summary>This group and everything below it.</summary>
    public IEnumerable<VaultGroup> AllGroups => Groups.SelectMany(g => g.AllGroups).Prepend(this);
}

public sealed record Field(string Name, string Value, bool Protected);

public sealed class EntryEdit
{
    public List<Field> Fields { get; init; } = [];
    public HashSet<string> RemoveAttachments { get; init; } = [];
    public Dictionary<string, byte[]> AddAttachments { get; init; } = [];
    /// <summary>Null leaves the tags or the expiry date as they are.</summary>
    public List<string>? Tags { get; init; }
    public (bool On, DateTime At)? Expiry { get; init; }
}

public sealed class VaultEntry(Vault vault, XElement element) : VaultItem(vault, element)
{
    public static readonly string[] Standard = ["Title", "UserName", "Password", "URL", "Notes"];

    public string this[string field] => (string?)Element.Elements("String").FirstOrDefault(s => (string?)s.Element("Key") == field)?.Element("Value") ?? "";
    public string Title => this["Title"];
    public string RawUserName => this["UserName"];
    public string UserName => Vault.Resolve(RawUserName);
    public string Password => Vault.Resolve(this["Password"]);
    public string HexId { get { try { return Convert.ToHexString(Convert.FromBase64String(Id)); } catch (FormatException) { return ""; } } }
    public List<string> Tags => ((string?)Element.Element("Tags") ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
    public bool Expired => Expires <= DateTime.Now;
    public string Passkey => this["KPEX_PASSKEY_RELYING_PARTY"];
    /// <summary>Newest first.</summary>
    public List<VaultEntry> History => (Element.Element("History")?.Elements("Entry") ?? []).Reverse().Select(e => new VaultEntry(Vault, e)).ToList();
    public Func<string, string> Resolve => s => Vault.Resolve(s);

    /// <summary>Fields another part of the app shows or that only a program uses.</summary>
    public static bool IsInternal(string name) => Standard.Contains(name) || Totp.IsTotpField(name) || name.StartsWith("KPEX_PASSKEY_") || name.StartsWith("KP2A_URL");
    public int HistoryCount => Element.Element("History")?.Elements("Entry").Count() ?? 0;
    public Totp? Totp => Totp.From(this);

    public List<Field> Fields => Element.Elements("String")
        .Select(s => new Field((string?)s.Element("Key") ?? "", (string?)s.Element("Value") ?? "",
            string.Equals((string?)s.Element("Value")?.Attribute("Protected"), "True", StringComparison.OrdinalIgnoreCase))).ToList();

    public List<string> Attachments => Element.Elements("Binary").Select(b => (string?)b.Element("Key") ?? "").ToList();

    public byte[] ReadAttachment(string name) =>
        Vault.Attachment(Element.Elements("Binary").First(b => (string?)b.Element("Key") == name).Element("Value")!);

    /// <summary>Every word must appear in a field that is not secret.</summary>
    public bool Matches(string query)
    {
        var text = string.Join('\n', Fields.Where(f => !f.Protected && f.Name != "Password").Select(f => f.Value)) + "\n" + (string?)Element.Element("Tags");
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }
}
