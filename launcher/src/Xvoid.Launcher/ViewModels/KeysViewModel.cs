using System.Collections.ObjectModel;
using System.Globalization;
using Xvoid.Launcher.Core;

namespace Xvoid.Launcher.ViewModels;

/// <summary>One of a button's two key slots: what is on it, and the buttons that change or clear it.</summary>
public sealed class KeySlot : ObservableObject
{
    readonly KeysViewModel _owner;
    readonly KeyRow _row;
    readonly int _index;
    bool _listening;

    internal KeySlot(KeysViewModel owner, KeyRow row, int index)
    {
        _owner = owner;
        _row = row;
        _index = index;
        ChangeCommand = new RelayCommand(() => _owner.Listen(this));
        ClearCommand = new RelayCommand(() => _owner.Assign(this, null));
    }

    public RelayCommand ChangeCommand { get; }
    public RelayCommand ClearCommand { get; }
    internal KeyRow Row => _row;
    internal int Index => _index;

    public bool IsListening
    {
        get => _listening;
        internal set { if (Set(ref _listening, value)) Raise(nameof(Text)); }
    }

    /// <summary>The key's everyday name, a dash when empty, a prompt while it waits for one.</summary>
    public string Text
    {
        get
        {
            if (_listening) return "Press a key…";
            var key = _row.Keys.ElementAtOrDefault(_index);
            return key is null ? "—" : Keybinds.Display(key);
        }
    }

    internal void Refresh() => Raise(nameof(Text));
}

public sealed class KeyRow : ObservableObject
{
    string _note = "";

    internal KeyRow(KeysViewModel owner, KeyAction action)
    {
        Id = action.Id;
        Label = action.Label;
        Primary = new KeySlot(owner, this, 0);
        Secondary = new KeySlot(owner, this, 1);
    }

    public string Id { get; }
    public string Label { get; }
    public KeySlot Primary { get; }
    public KeySlot Secondary { get; }
    internal List<string> Keys { get; set; } = new();

    /// <summary>Set when a key of this button is also on another one.</summary>
    public string Note { get => _note; internal set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => _note.Length > 0;
}

public sealed class KeyGroupViewModel
{
    public KeyGroupViewModel(string title, string? hint, IEnumerable<KeyRow> rows)
    {
        Title = title;
        Hint = hint ?? "";
        Rows = new ObservableCollection<KeyRow>(rows);
    }

    public string Title { get; }
    public string Hint { get; }
    public bool HasHint => Hint.Length > 0;
    public ObservableCollection<KeyRow> Rows { get; }
}

/// <summary>
/// Settings, Keys: the mouse and keyboard keys of bindings.ini, each button with two slots, changed by pressing the key wanted. The
/// file is the one the engine reads and F1 in the game edits; it is read again whenever the page is shown and written at each change.
/// </summary>
public sealed class KeysViewModel : ObservableObject
{
    readonly AppModel _app;
    readonly Action _changed;
    string _text = "";
    KeySlot? _listening;
    string _status = "";

    public KeysViewModel(AppModel app, Action changed)
    {
        _app = app;
        _changed = changed;
        ResetCommand = new RelayCommand(Reset);
        SensitivityUpCommand = new RelayCommand(() => Nudge(+0.015));
        SensitivityDownCommand = new RelayCommand(() => Nudge(-0.015));
        Reload();
    }

    public RelayCommand ResetCommand { get; }
    public RelayCommand SensitivityUpCommand { get; }
    public RelayCommand SensitivityDownCommand { get; }
    public ObservableCollection<KeyGroupViewModel> Groups { get; } = new();

    ControlScheme Scheme => _app.Settings.ControlScheme;

    public bool IsDefaultScheme
    {
        get => Scheme == ControlScheme.Default;
        set { if (value) Choose(ControlScheme.Default); }
    }

    public bool IsClassicScheme
    {
        get => Scheme == ControlScheme.Classic;
        set { if (value) Choose(ControlScheme.Classic); }
    }

    public string SchemeHint => Scheme == ControlScheme.Default
        ? "Left stick click runs (again to sprint), A jumps, B crouches. Make the game's Settings, Control Scheme say Default."
        : "A runs, X jumps, B is melee, left stick click crouches. Make the game's Settings, Control Scheme say Classic.";

    public bool IsListening => _listening is not null;

    /// <summary>What the page says under the keys: what a click does, or what just happened.</summary>
    public string Status
    {
        get => _status.Length > 0 ? _status : _listening is not null
            ? "Press the key or mouse button you want (Esc cancels; click the same box again for the left mouse button)."
            : "Click a box, then press a key. Right-click a box to clear it. Changes are saved at once and apply at the next start.";
        private set { _status = value; Raise(); }
    }

    public string SensitivityText => Keybinds.SensitivityOf(_text).ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>Reads the file again (the game's own F1 menu edits it too) and rebuilds the rows.</summary>
    public void Reload()
    {
        CancelListening();
        // A file an older launcher copied from the engine, with none of its keys changed, gets the Default layout.
        if (_app.Settings.MouseKeyboard) Plans.EnsureBindings(_app.Paths, Scheme);
        else Keybinds.Migrate(_app.Paths, Scheme);
        _text = Keybinds.Load(_app.Paths, Scheme);
        Groups.Clear();
        foreach (var g in Keybinds.Groups(Scheme))
            Groups.Add(new KeyGroupViewModel(g.Title, g.Hint, g.Actions.Select(a => new KeyRow(this, a))));
        Fill();
        foreach (var n in new[] { nameof(IsDefaultScheme), nameof(IsClassicScheme), nameof(SchemeHint), nameof(SensitivityText), nameof(Status) }) Raise(n);
    }

    IEnumerable<KeyRow> Rows => Groups.SelectMany(g => g.Rows);

    void Fill()
    {
        foreach (var r in Rows)
        {
            r.Keys = Keybinds.Keys(_text, r.Id);
            r.Primary.Refresh();
            r.Secondary.Refresh();
            r.Note = "";
        }
        var label = Rows.ToDictionary(r => r.Id, r => r.Label);
        foreach (var (key, ids) in Keybinds.Clashes(_text))
            foreach (var r in Rows.Where(r => ids.Contains(r.Id)))
            {
                var others = ids.Where(i => i != r.Id && label.ContainsKey(i)).Select(i => label[i]);
                r.Note = $"{Keybinds.Display(key)} is also {string.Join(" and ", others)}";
            }
    }

    // ---------------------------------------------------------------- changing a key

    internal void Listen(KeySlot slot)
    {
        var again = ReferenceEquals(_listening, slot);
        CancelListening();
        if (again) return;   // a second click on a waiting box is the left mouse button: the page sends that to Hear
        _listening = slot;
        slot.IsListening = true;
        _status = "";
        Raise(nameof(IsListening));
        Raise(nameof(Status));
    }

    void CancelListening()
    {
        if (_listening is null) return;
        _listening.IsListening = false;
        _listening = null;
        Raise(nameof(IsListening));
        Raise(nameof(Status));
    }

    /// <summary>The slot waiting for a key, so the page can tell a click on it from a click elsewhere.</summary>
    internal KeySlot? Waiting => _listening;

    /// <summary>The page heard a key or mouse button while a slot waited: a Windows virtual key, or 0 for Esc (cancel).</summary>
    public void Hear(int virtualKey)
    {
        if (_listening is not { } slot) return;
        if (virtualKey == 0x1B) { CancelListening(); return; }
        var name = Keybinds.NameOfVirtualKey(virtualKey);
        if (name is null) { Status = "That key can't be used here."; return; }
        // F1 is the engine's own menu key; the mouse is freed there, so it could never reach the game.
        if (virtualKey == 0x70) { Status = "F1 opens the engine's menu in the game, so it can't be a button."; return; }
        Assign(slot, name);
    }

    internal void Assign(KeySlot slot, string? key)
    {
        CancelListening();
        var row = slot.Row;
        var keys = Keybinds.WithSlot(row.Keys, slot.Index, key);
        _text = Keybinds.SetKeys(_text, row.Id, keys);
        Save();
        Fill();
        Status = key is null ? $"{row.Label}: cleared." : $"{row.Label}: {Keybinds.Display(key)}.";
    }

    void Choose(ControlScheme scheme)
    {
        if (Scheme == scheme) return;
        // Keys still on the other scheme's untouched layout follow it; anything the person changed stays as it is.
        var follow = Keybinds.MatchesScheme(_text, Scheme);
        _app.Settings.ControlScheme = scheme;
        _app.Save();
        if (follow) _text = Keybinds.KeepDriving(Keybinds.Template(scheme, Keybinds.SensitivityOf(_text)), _text);
        else Status = "Your own keys were kept; use Reset keys to take this scheme's layout.";
        if (follow) Save();
        Reload();
    }

    void Reset()
    {
        _text = Keybinds.Template(Scheme, Keybinds.SensitivityOf(_text));
        Save();
        Reload();
        Status = $"Keys set to the {Scheme} layout.";
    }

    void Nudge(double step)
    {
        _text = Keybinds.WithSensitivity(_text, Keybinds.SensitivityOf(_text) + step);
        Save();
        Raise(nameof(SensitivityText));
    }

    void Save()
    {
        try { Keybinds.Save(_app.Paths, _text); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = "Could not save the keys: " + e.Message; return; }
        _changed();
    }
}
