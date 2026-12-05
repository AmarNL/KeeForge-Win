using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>The selected entry, and its editor.</summary>
public sealed partial class DatabaseWindow
{
    private void ShowDetail()
    {
        if (_editor != null) return;
        var n = _entries.SelectedItems?.Count ?? 0;
        _detail.Child = One is { } e ? new ScrollViewer { Content = Details(e) }
            : n > 1 ? Ui.Empty("list", Ui.Plural(n, "Entry", "Entries") + " Selected", "Right-click the selection to move or delete it.")
            : Ui.Empty("key", "Select an Entry", "Choose an entry to view or edit its details.");
    }

    private Control Details(VaultEntry e)
    {
        var deleted = _vault!.InBin(e);
        var icon = new Button { Content = Glyph.For(e, 52), Width = 72, Height = 72, IsEnabled = CanEdit && !deleted, CornerRadius = new CornerRadius(14) }.With("icon");
        (icon.Width, icon.Height) = (72, 72);
        ToolTip.SetTip(icon, "Change Icon");
        icon.Click += async (_, _) => { if (await Dialogs.PickIcon(this, e.Icon) is { } i) await App.Try(this, () => Change(v => { v.SetIcon(v.Entry(e.Id), i); return e.Id; })); };
        var sub = string.Join(" · ", new[] { e.Parent?.Name, e.Modified is { } m ? $"Modified {Ui.Ago(m)}" : null }.Where(s => s != null));
        var head = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0), Spacing = 3, Children = { Ui.Wrapped(e.Title.Length > 0 ? e.Title : "(untitled)", "bold", 26), Ui.Text(sub, "secondary") } };
        var edit = deleted ? Ui.Button("Restore", "capsule", () => _vault.PreviousGroup(e) != null ? Move(null) : MoveEntries()) : Ui.Button("Edit", "capsule", EditEntry).Named("EditButton");
        (edit.IsVisible, edit.VerticalAlignment) = (CanEdit, VerticalAlignment.Center);

        var page = new StackPanel { Spacing = 20, MaxWidth = 760, Margin = new Thickness(40, 12, 40, 32) };
        page.Children.Add(Ui.Columns("Auto,*,Auto", icon, head, edit));

        var sites = e.Fields.Where(f => f.Name == "URL" || f.Name.StartsWith("KP2A_URL")).Where(f => f.Value.Length > 0).ToList();
        page.Children.Add(Ui.Card([
            Plain("Username", e.UserName),
            e.Password.Length > 0 ? Secret("Password", e.Password, meter: true) : null,
            .. sites.Select((f, i) => Website(i == 0 ? "Website" : $"Website {i + 1}", _vault.Resolve(f.Value))),
            e.Totp is { } totp ? Ui.Field("Verification Code", new CodeView(totp, 22), Ui.CopyButton("Copy Verification Code", () => Copy("Verification code", totp.Code(DateTimeOffset.Now)))) : null]));

        if (e.Passkey.Length > 0)
            page.Children.Add(Ui.Card([
                Ui.Field("Passkey", new StackPanel { Margin = new Thickness(0, 6), Spacing = 2, Children = { Ui.Text($"Saved for {e.Passkey}", "bold"), Ui.Wrapped("Use it with an app that signs in with passkeys. KeeForge-X keeps it safe here.", "secondary", 11) } }),
                Plain("Relying Party", e.Passkey), Plain("Username", e["KPEX_PASSKEY_USERNAME"])]));

        page.Children.Add(Ui.Card(e.Fields.Where(f => !VaultEntry.IsInternal(f.Name) && f.Value.Length > 0).Select(f => f.Protected ? Secret(f.Name, f.Value) : Plain(f.Name, f.Value))));
        if (e["Notes"].Length > 0) page.Children.Add(Ui.Card([Notes(e["Notes"])]));
        page.Children.Add(Ui.Card(e.Attachments.Select(name => Ui.Field("Attachment", Ui.Text(name), Ui.IconButton("open", "Save As…", () => SaveAttachment(e, name))))));
        if (e.Tags.Count > 0)
        {
            var tags = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 5) };
            tags.Children.AddRange(e.Tags.Select(t => new Border { Child = Ui.Text(t, "", 12), CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 2) }.With("pill")));
            page.Children.Add(Ui.Card([Ui.Field("Tags", tags)]));
        }

        static string Date(DateTime d) => d.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture);
        var foot = Ui.Line(5, Ui.Text((e.Created is { } c ? $"Created {Date(c)} · " : "") + (e.Expires is { } x ? $"{(e.Expired ? "Expired" : "Expires")} {Date(x)}" : "Never expires"), e.Expired ? "danger" : "secondary", 12));
        if (e.HistoryCount > 0) foot.Children.AddRange([Ui.Text("·", "secondary", 12), Ui.Button(Ui.Plural(e.HistoryCount, "Earlier Version", "Earlier Versions"), "link", () => ShowHistory(e))]);
        foot.HorizontalAlignment = HorizontalAlignment.Center;
        page.Children.Add(foot);
        foreach (var gone in page.Children.Where(x => !x.IsVisible).ToList()) page.Children.Remove(gone);
        return page;
    }

    private Control? Plain(string label, string value) => value.Length == 0 ? null
        : Ui.Field(label, new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap }, Ui.CopyButton($"Copy {label}", () => Copy(label, value)));

    private Control Secret(string label, string value, bool meter = false)
    {
        var text = new SelectableTextBlock { Text = Ui.Hidden, TextWrapping = TextWrapping.Wrap, FontFamily = Ui.Mono };
        var strength = new ContentControl();
        var shown = false;
        Button eye = null!;
        eye = Ui.IconButton("eye", $"Show or Hide {label}", () =>
        {
            shown = !shown;
            eye.Content = new Glyph(shown ? "eyeoff" : "eye");
            if (shown) Ui.Colour(text, value);
            else { text.Inlines = null; text.Text = Ui.Hidden; }
            strength.Content = shown && meter ? Ui.Strength(value) : null;
        });
        return Ui.Field(label, new StackPanel { Spacing = 4, Children = { text, strength } }, eye,
            Ui.IconButton("large", "Show in Large Type", () => LargeType.Show(this, value)), Ui.CopyButton($"Copy {label}", () => Copy(label, value))).With("band");
    }

    private Control Website(string label, string value)
    {
        var shown = value.Contains("://") ? value[(value.IndexOf("://") + 3)..].TrimEnd('/') : value;
        // Only web links: a database may come from elsewhere, and other schemes can start programs.
        var uri = Uri.TryCreate(value.Contains("://") ? value : "https://" + value, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u : null;
        Task Open() => uri == null ? Task.CompletedTask : Launcher.LaunchUriAsync(uri);
        Control link = uri == null ? new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap } : Ui.Button("", "link", Open);
        if (link is Button b) (b.Content, b.HorizontalAlignment) = (Ui.Text(shown, "accent"), HorizontalAlignment.Left);
        return Ui.Field(label, link, uri == null ? null : Ui.IconButton("open", "Open Website", Open), Ui.CopyButton($"Copy {label}", () => Copy(label, value)));
    }

    private Control Notes(string value)
    {
        var text = new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap, MaxLines = 6 };
        var box = new StackPanel { Spacing = 4, Margin = new Thickness(0, 5), Children = { text } };
        if (value.Count(c => c == '\n') > 5 || value.Length > 420)
        {
            Button more = null!;
            more = Ui.Button("Show More", "link", () => (text.MaxLines, more.Content) = text.MaxLines == 0 ? (6, "Show More") : (0, "Show Less"));
            box.Children.Add(more);
        }
        return Ui.Field("Notes", box, Ui.CopyButton("Copy Notes", () => Copy("Notes", value)));
    }

    private async Task SaveAttachment(VaultEntry e, string name)
    {
        if (await Files.Save(this, "Save Attachment", Path.GetFileName(name)) is not { } path) return;
        await File.WriteAllBytesAsync(path, e.ReadAttachment(name));
        Say("Attachment saved");
    }

    // --- Earlier versions ---

    private async Task ShowHistory(VaultEntry e)
    {
        var d = new Dialog("History", 520);
        var rows = new List<Control?>();
        foreach (var old in e.History)
        {
            var names = e.Fields.Concat(old.Fields).Select(f => f.Name).Distinct().ToList();
            var changed = names.Where(n => e[n] != old[n]).Select(n => n switch { "UserName" => "Username", "URL" => "Website", _ when Totp.IsTotpField(n) => "Verification Code", _ => n }).Distinct().ToList();
            var text = new StackPanel
            {
                Margin = new Thickness(14, 8), Spacing = 2,
                Children = { Ui.Text(old.Modified?.ToString("f", CultureInfo.CurrentCulture) ?? "Unknown date", "bold"), Ui.Wrapped(changed.Count == 0 ? "Same as the current version" : "Changed: " + string.Join(", ", changed), "secondary", 11) },
            };
            var show = Ui.CopyButton("Copy This Version's Password", () => Copy("Password", old.Password));
            show.IsVisible = old.Password.Length > 0;
            var back = Ui.Button("Restore…", "capsule", async () =>
            {
                if (!await Dialogs.Confirm(d, "Restore This Version?", "The entry's current contents are kept as a new history version, so you can undo this.", "Restore", danger: false)) return;
                var when = old.Modified;
                d.Close();
                await Change(v =>
                {
                    var entry = v.Entry(e.Id);
                    v.Restore(entry, entry.History.FirstOrDefault(h => h.Modified == when) ?? throw new VaultException("This version is no longer part of the entry."));
                    return e.Id;
                });
            });
            (back.IsVisible, back.VerticalAlignment, back.Margin) = (CanEdit, VerticalAlignment.Center, new Thickness(6, 0, 10, 0));
            rows.Add(Ui.Columns("*,Auto,Auto", text, show, back));
        }
        d.Body.Children.Add(new ScrollViewer { MaxHeight = 380, Content = Ui.Card(rows) });
        d.AddButton("OK", "primary", () => { d.Close(); return Task.CompletedTask; });
        await d.ShowDialog(this);
    }

    // --- Editing happens in place of the details ---

    private void NewEntry() { if (CanEdit && _editor == null) StartEditor(null); }
    private void EditEntry() { if (CanEdit && _editor == null && One is { } e && !_vault!.InBin(e)) StartEditor(e); }

    private void StartEditor(VaultEntry? e)
    {
        _editor = new EntryEditor(_vault!, e, Target, () => SaveEditor(), CancelEditor);
        _detail.Child = _editor;
        _sidePane.IsEnabled = _listPane.IsEnabled = false;
    }

    private void StopEditor()
    {
        _editor = null;
        _sidePane.IsEnabled = _listPane.IsEnabled = true;
        ShowDetail();
        _entries.Focus();
    }

    private async Task CancelEditor()
    {
        if (_editor is { Changed: true } && !await Dialogs.Confirm(this, "Discard Changes?", "Your changes to this entry haven't been saved.", "Discard")) return;
        if (_editor != null) StopEditor();
    }

    private async Task<bool> SaveEditor(bool quiet = false)
    {
        if (_editor is not { } editor || editor.Build(strict: !quiet) is not { } edit) return false;
        var (id, group) = (editor.Entry?.Id, editor.Group.Id);
        StopEditor();
        return await Change(v =>
        {
            if (id == null) return v.AddEntry(v.Group(group), edit).Id;
            v.UpdateEntry(v.Entry(id), edit);
            return id;
        }, quiet);
    }
}
