using System.Security.Cryptography;
using KeeForgeX.Core;

namespace KeeForgeX.Tests;

/// <summary>Runs against sample vaults from KeeForge, several written by other KeePass apps.</summary>
public sealed class VaultTests : IDisposable
{
    internal static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private readonly string _dir = Directory.CreateTempSubdirectory("kfw").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    internal static VaultEntry Find(Vault v, string title) => v.Root.AllEntries.Single(e => e.Title == title);
    private string Copy(string fixture)
    {
        var to = Path.Combine(_dir, Path.GetFileName(fixture));
        File.Copy(Path.Combine(Fixtures, fixture), to);
        return to;
    }

    public static TheoryData<string, string, string, string> Known => new()
    {
        { "test.kdbx", "testpassword123", "Twitter", "twitterpass123" },
        { "demo-keyfile.kdbx", "demo", "KeyFile Test Entry", "keyfilepass123" },
        { "kitchen-sink.kdbx", "testpassword123", "Multi Attachment Entry", "entry-password-1" },
        { "foreign-chacha20.kdbx", "foreign-chacha20", "Foreign Entry Alpha", "ForeignAlphaSecret1" },
        { "foreign-twofish.kdbx", "foreign-twofish", "Foreign Entry Alpha", "ForeignAlphaSecret1" },
        { "unknown-inner-header.kdbx", "unknown-inner-header", "Inner Header Entry", "UnknownHeaderSecret1" },
        { "argon2-high-iterations.kdbx", "argon2-high-iterations", "High Iteration Entry", "HighIterationSecret1" },
        { "keepassxc-recycled.kdbx", "keepassxc-recycled", "Recycled Login", "RecycledLoginSecret1" },
    };

    private static byte[]? KeyFor(string f) => f == "demo-keyfile.kdbx" ? File.ReadAllBytes(Path.Combine(Fixtures, "demo-keyfile.key")) : null;

    [Theory, MemberData(nameof(Known))]
    public void Opens_edits_saves_and_reopens(string file, string password, string title, string secret)
    {
        var path = Copy(file);
        var v = Vault.Open(path, password, KeyFor(file));
        Assert.Equal(secret, Find(v, title)["Password"]);
        var before = v.Root.AllEntries.Select(Describe).ToList();

        v.AddEntry(v.Root, new EntryEdit { Fields = [new("Title", "Added é", false), new("Password", "p\r\n\u0001ß", true), new("Notes", "a\nb\r\nc", false)] });
        v.Save();

        var again = Vault.Open(path, password, KeyFor(file));
        var added = Find(again, "Added é");
        Assert.Equal("p\r\n\u0001ß", added["Password"]);
        Assert.Equal("a\nb\r\nc", added["Notes"]);
        Assert.Equal(before, again.Root.AllEntries.Where(e => e.Title != "Added é").Select(Describe));
    }

    private static string Describe(VaultEntry e) => string.Join("|", e.Id, e.HistoryCount, string.Join(",", e.Fields),
        string.Join(",", e.Attachments.Select(a => a + Convert.ToHexString(SHA256.HashData(e.ReadAttachment(a))))));

    [Fact]
    public void Legacy_vault_is_read_only()
    {
        var v = Vault.Open(Copy("legacy-kdbx31.kdbx"), "testpassword123", null);
        Assert.True(v.ReadOnly);
        Assert.NotEmpty(v.Root.AllEntries);
        Assert.Throws<VaultException>(() => v.AddGroup(v.Root, "x"));
    }

    [Fact]
    public void Wrong_password_and_damage_are_told_apart()
    {
        var path = Copy("test.kdbx");
        Assert.Throws<WrongKeyException>(() => Vault.Open(path, "nope", null));
        Assert.Throws<WrongKeyException>(() => Vault.Open(Copy("legacy-kdbx31.kdbx"), "nope", null));
        var data = File.ReadAllBytes(path);
        data[^200] ^= 1;
        File.WriteAllBytes(path, data);
        Assert.IsNotType<WrongKeyException>(Assert.ThrowsAny<VaultException>(() => Vault.Open(path, "testpassword123", null)));
        File.WriteAllBytes(path, data[..300]);
        Assert.ThrowsAny<VaultException>(() => Vault.Open(path, "testpassword123", null));
    }

    [Fact]
    public void Attachments_match_the_recorded_hashes()
    {
        var e = Find(Vault.Open(Copy("kitchen-sink.kdbx"), "testpassword123", null), "Multi Attachment Entry");
        Assert.Equal("BCC1C6CD101BD5B27356A7004361FD1E1FF74ED2EF416E3252997D328EFD3727", Convert.ToHexString(SHA256.HashData(e.ReadAttachment("note-ü.txt"))));
        Assert.Equal("3EC322A42990A3067CC6C73F3856A86E55BDD8BAF19D2166954A8FB319329A72", Convert.ToHexString(SHA256.HashData(e.ReadAttachment("pixel.png"))));
    }

    [Fact]
    public void Attachments_add_and_remove_without_disturbing_others()
    {
        var path = Copy("kitchen-sink.kdbx");
        var v = Vault.Open(path, "testpassword123", null);
        var e = Find(v, "Dedup Entry A");
        v.UpdateEntry(e, new EntryEdit { Fields = e.Fields, RemoveAttachments = [.. e.Attachments], AddAttachments = { ["new.txt"] = [1, 2, 3] } });
        v.Delete(Find(v, "Multi Attachment Entry"));
        v.Delete(Find(v, "Multi Attachment Entry"));
        v.Save();
        v = Vault.Open(path, "testpassword123", null);
        Assert.Equal(["new.txt"], Find(v, "Dedup Entry A").Attachments);
        Assert.Equal([1, 2, 3], Find(v, "Dedup Entry A").ReadAttachment("new.txt"));
        Assert.Equal("FD184A4F05CF3D4F39AB726BDA3D3A923DA30E9AB2D6697B69C2D39D7EA1AB18", Convert.ToHexString(SHA256.HashData(Find(v, "Dedup Entry B").ReadAttachment("shared.bin"))));
    }

    [Fact]
    public void Edit_keeps_history_and_unknown_data()
    {
        var path = Copy("kitchen-sink.kdbx");
        var v = Vault.Open(path, "testpassword123", null);
        var e = Find(v, "Controlled Unknowns");
        var count = e.HistoryCount;
        v.UpdateEntry(e, new EntryEdit { Fields = e.Fields.Select(f => f.Name == "Password" ? f with { Value = "changed" } : f).ToList() });
        v.Save();
        e = Find(Vault.Open(path, "testpassword123", null), "Controlled Unknowns");
        Assert.Equal("changed", e["Password"]);
        Assert.Equal(count + 1, e.HistoryCount);
        Assert.Contains("RoundTripEntryValue-Expected", e.Element.ToString());
        Assert.Contains("RoundTrip Login", e.Element.ToString());
    }

    [Fact]
    public void Delete_uses_the_bin_then_deletes_for_good()
    {
        var path = Copy("test.kdbx");
        var v = Vault.Open(path, "testpassword123", null);
        v.Delete(Find(v, "Twitter"));
        Assert.Contains(v.RecycleBin()!.Entries, e => e.Title == "Twitter");
        Assert.True(v.DeletesPermanently(Find(v, "Twitter")));
        v.Delete(Find(v, "Twitter"));
        v.Save();
        Assert.DoesNotContain(Vault.Open(path, "testpassword123", null).Root.AllEntries, e => e.Title == "Twitter");
    }

    [Fact]
    public void Save_refuses_to_overwrite_outside_changes_and_keeps_backups()
    {
        var path = Copy("test.kdbx");
        var original = File.ReadAllBytes(path);
        var backups = Path.Combine(_dir, "backups");
        var a = Vault.Open(path, "testpassword123", null);
        var b = Vault.Open(path, "testpassword123", null);
        a.AddGroup(a.Root, "From A");
        a.Save(backups);
        Assert.Equal(original, File.ReadAllBytes(Directory.GetFiles(backups).Single()));
        b.AddGroup(b.Root, "From B");
        Assert.Throws<VaultConflictException>(() => b.Save(backups));
        Assert.True(b.Dirty);
        File.Delete(path);
        Assert.Throws<VaultConflictException>(() => b.Save(backups));
    }

    [Fact]
    public void Save_keeps_links_and_private_permissions()
    {
        if (OperatingSystem.IsWindows()) return;
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var path = Copy("test.kdbx");
        File.SetUnixFileMode(path, ownerOnly | UnixFileMode.GroupRead);
        var link = Path.Combine(_dir, "link.kdbx");
        File.CreateSymbolicLink(link, path);
        var backups = Path.Combine(_dir, "backups");

        var v = Vault.Open(link, "testpassword123", null);
        v.AddGroup(v.Root, "Linked");
        v.Save(backups);

        Assert.NotNull(File.ResolveLinkTarget(link, false));
        Assert.Contains(Vault.Open(path, "testpassword123", null).Root.Groups, g => g.Name == "Linked");
        Assert.Equal(ownerOnly | UnixFileMode.GroupRead, File.GetUnixFileMode(path));
        Assert.Equal(ownerOnly, File.GetUnixFileMode(Directory.GetFiles(backups).Single()));
    }

    [Fact]
    public void Creates_a_new_vault()
    {
        var path = Path.Combine(_dir, "new.kdbx");
        var v = Vault.Create(path, "pässword", null, "Mine");
        v.AddEntry(v.AddGroup(v.Root, "Web"), new EntryEdit { Fields = [new("Title", "One", false), new("Password", "two", true)] });
        v.Save();
        v = Vault.Open(path, "pässword", null);
        Assert.Equal(("Mine", "two"), (v.Name, Find(v, "One")["Password"]));
        Assert.Throws<VaultException>(() => Vault.Create(path, "", null, "x"));
        // Creating over an existing file must not silently replace it.
        Assert.Throws<VaultConflictException>(() => Vault.Create(path, "x", null, "x").Save());
    }

    [Fact]
    public void Restore_duplicate_tags_and_expiry_survive_a_save()
    {
        var path = Copy("test.kdbx");
        var v = Vault.Open(path, "testpassword123", null);
        var e = Find(v, "Twitter");
        var at = new DateTime(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        v.UpdateEntry(e, new EntryEdit { Fields = e.Fields.Select(f => f.Name == "Password" ? f with { Value = "new" } : f).ToList(), Tags = ["one", "two"], Expiry = (true, at) });
        v.Duplicate(e);
        v.Save();

        v = Vault.Open(path, "testpassword123", null);
        var both = v.Root.AllEntries.Where(x => x.Title == "Twitter").ToList();
        Assert.Equal(2, both.Select(x => x.Id).Distinct().Count());
        Assert.All(both, x => Assert.Equal((at.ToLocalTime(), "one,two", "new"), (x.Expires!.Value, string.Join(",", x.Tags), x.Password)));
        Assert.Equal(0, both[1].HistoryCount);

        var (id, versions) = (both[0].Id, both[0].HistoryCount);
        v.Restore(both[0], both[0].History[0]);
        v.Save();
        e = Vault.Open(path, "testpassword123", null).Root.AllEntries.Single(x => x.Id == id);
        Assert.Equal(("twitterpass123", "new", versions + 1), (e.Password, e.History[0].Password, e.HistoryCount));
    }

    [Fact]
    public void Master_key_changes_and_a_new_key_file_opens_the_vault()
    {
        var path = Copy("test.kdbx");
        var key = Passwords.NewKeyFile();
        var v = Vault.Open(path, "testpassword123", null);
        var entries = v.Root.AllEntries.Select(Describe).ToList();
        v.ChangeKey("next", key);
        v.Save();
        Assert.Throws<WrongKeyException>(() => Vault.Open(path, "testpassword123", null));
        Assert.Throws<WrongKeyException>(() => Vault.Open(path, "next", null));
        Assert.Equal(entries, Vault.Open(path, "next", key).Root.AllEntries.Select(Describe));
        Assert.Equal(entries, v.Reopen().Root.AllEntries.Select(Describe));
    }

    [Fact]
    public void References_and_moves()
    {
        var v = Vault.Open(Copy("test.kdbx"), "testpassword123", null);
        var e = Find(v, "Twitter");
        var r = v.AddEntry(v.Root, new EntryEdit { Fields = [new("Title", "Ref", false), new("Password", $"a{{REF:P@I:{e.HexId}}}b", true), new("UserName", "{REF:U@I:00}", false)] });
        Assert.Equal(("atwitterpass123b", "{REF:U@I:00}"), (r.Password, r.UserName));
        var (a, b) = (v.AddGroup(v.Root, "A"), v.AddGroup(v.Root, "B"));
        v.Move(b, a);
        Assert.Throws<VaultException>(() => v.Move(a, b));
        Assert.Equal("B", a.Groups.Single().Name);
    }

    [Fact]
    public void Generator_and_strength()
    {
        var all = Passwords.Generate(new());
        Assert.True(all.Length == 20 && !all.Any("Il1O0|`'\"".Contains));
        Assert.Equal(4, Passwords.Strength(all).Level);
        var phrase = Passwords.Generate(new() { Passphrase = true });
        Assert.Equal((6, 78), (phrase.Split('-').Length, Passwords.Strength(phrase).Bits));
        Assert.Equal(1, Passwords.Strength("demo").Level);
    }

    [Theory]
    [InlineData("SHA1", 59, "94287082", "12345678901234567890")]
    [InlineData("SHA256", 59, "46119246", "12345678901234567890123456789012")]
    [InlineData("SHA512", 1111111109, "25091201", "1234567890123456789012345678901234567890123456789012345678901234")]
    public void Totp_matches_rfc6238(string alg, long time, string code, string secret) =>
        Assert.Equal(code, new Totp(System.Text.Encoding.ASCII.GetBytes(secret), 30, 8, alg).Code(DateTimeOffset.FromUnixTimeSeconds(time)));

    [Fact]
    public void Totp_is_read_from_the_vault()
    {
        var t = Find(Vault.Open(Copy("kitchen-sink.kdbx"), "testpassword123", null), "TOTP Login").Totp!;
        Assert.Equal((30, 6), (t.Period, t.Digits));
        Assert.Equal(Totp.Base32("JBSWY3DPEHPK3PXP"), t.Secret);
        Assert.Equal(6, Totp.Parse("key=JBSWY3DPEHPK3PXP&step=60")!.Digits);
        Assert.Null(Totp.Parse("otpauth://hotp/x?secret=JBSWY3DPEHPK3PXP"));
    }

    [Fact]
    public void Reopens_with_the_key_the_file_still_has()
    {
        var path = Path.Combine(_dir, "reopen.kdbx");
        var v = Vault.Create(path, "old", null, "Reopen");
        v.Save();
        v.ChangeKey("new", null);
        Assert.Equal("Reopen", v.Reopen().Name);
        v.Save();
        Assert.Equal("Reopen", v.Reopen().Name);
        Assert.Throws<WrongKeyException>(() => Vault.Open(path, "old", null));
        Assert.Throws<VaultException>(() => v.Entry("gone"));
    }
}
