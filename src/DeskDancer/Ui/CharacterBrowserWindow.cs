using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeskDancer.Characters;

namespace DeskDancer.Ui;

/// <summary>
/// Every character there is, in one place, with a search box and a filter by asset pack.
/// It is made for a lot of mates: the list is virtualised, so only the rows on screen are
/// made, and the search runs as you type. A character can be given to the mate this was
/// opened for, or added as a new mate, and asset packs can be installed from here.
/// </summary>
public sealed class CharacterBrowserWindow : Window
{
    static readonly IBrush Page = Brush("#1d2033"), CardFill = Brush("#2a2e45"), CardEdge = Brush("#474c6b"),
        Field = Brush("#171a2a"), Accent = Brush("#3cf2ff"), AccentDark = Brush("#1f8a99"), Ink = Brush("#e8ebff"),
        Muted = Brush("#9aa0c3"), Warning = Brush("#ffb85c"), ButtonFill = Brush("#343955"), ButtonHover = Brush("#42486b");

    static SolidColorBrush Brush(string colour) => new(Color.Parse(colour));

    /// <summary>The pack filter's value for characters that are in no asset pack.</summary>
    public const string Ungrouped = "";

    readonly App _app;
    readonly TextBox _search = new()
    {
        PlaceholderText = "Search characters or packs...",
        Background = Field,
        Foreground = Ink,
        BorderBrush = AccentDark,
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(10, 6),
        VerticalAlignment = VerticalAlignment.Center,
    };
    readonly ComboBox _pack = new()
    {
        MinWidth = 200,
        Background = ButtonFill,
        Foreground = Ink,
        BorderBrush = AccentDark,
        CornerRadius = new CornerRadius(6),
        HorizontalAlignment = HorizontalAlignment.Right,
    };
    readonly ListBox _list = new()
    {
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
    };
    readonly TextBlock _count = new() { Foreground = Muted, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _status = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    readonly Button _use, _add;

    List<CharacterInfo> _all = [];
    List<CharacterInfo> _visible = [];
    List<string> _packLabels = [];
    List<string?> _packKeys = [];
    IReadOnlyList<CharacterInfo>? _given;
    MateWindow? _mate;
    bool _filling;

    public CharacterBrowserWindow(App app, MateWindow? mate = null)
    {
        _app = app;
        _mate = mate;

        Title = "DeskDancer - Characters";
        Width = 760;
        Height = 640;
        MinWidth = 540;
        MinHeight = 360;
        Background = Page;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Restyle();

        _search.TextChanged += (_, _) => Apply();
        _pack.SelectionChanged += (_, _) => { if (!_filling) Apply(); };
        _list.SelectionChanged += (_, _) => UpdateActions();
        _list.DoubleTapped += (_, _) => Use();
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Use();
                e.Handled = true;
            }
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.ItemTemplate = new FuncDataTemplate<CharacterInfo>((character, _) => BuildRow(character), supportsRecycling: false);

        _use = Press("Use for this mate", Use);
        _add = Press("Add as new mate", Add);
        var installZip = Press("Install .zip...", InstallZip);
        var installFolder = Press("Install folder...", InstallFolder);
        var reload = Press("Reload", () =>
        {
            _app.ReloadCharacters();
            Refresh();
            Say($"Found {_all.Count} characters.", problem: false);
        });

        var title = new TextBlock
        {
            Text = Title,
            Foreground = Accent,
            FontSize = 22,
            FontWeight = FontWeight.SemiBold,
        };
        var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,220"), Margin = new Thickness(0, 10, 0, 8) };
        Grid.SetColumn(_search, 0);
        Grid.SetColumn(_pack, 2);
        searchRow.Children.Add(_search);
        searchRow.Children.Add(_pack);

        var actions = Buttons(installZip, installFolder, reload, _use, _add);
        actions.Margin = new Thickness(0, 8, 0, 2);

        var top = new StackPanel { Children = { title, searchRow, CountRow() } };
        var bottom = new StackPanel { Children = { actions, _status } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);

        var card = new Border
        {
            Background = CardFill,
            BorderBrush = CardEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12),
            Child = _list,
        };
        top.Margin = new Thickness(0, 0, 0, 8);
        bottom.Margin = new Thickness(0, 8, 0, 0);

        var page = new DockPanel { Margin = new Thickness(14) };
        page.Children.Add(top);
        page.Children.Add(bottom);
        page.Children.Add(card);
        Content = new Border { Background = Page, Child = page };

        Opened += (_, _) =>
        {
            Refresh();
            _search.Focus();
        };
        Refresh();
    }

    /// <summary>What is in the search box.</summary>
    public string SearchText => _search.Text ?? "";

    /// <summary>
    /// The asset pack being shown: null for all of them, "" for those in none, and otherwise
    /// the pack's path ("pokemon").
    /// </summary>
    public string? SelectedPack =>
        _pack.SelectedIndex >= 0 && _pack.SelectedIndex < _packKeys.Count ? _packKeys[_pack.SelectedIndex] : null;

    /// <summary>The characters the search and the pack filter leave showing, in the library's order.</summary>
    public IReadOnlyList<CharacterInfo> VisibleCharacters => _visible;

    /// <summary>Every character the window was given, before filtering.</summary>
    public IReadOnlyList<CharacterInfo> AllCharacters => _all;

    /// <summary>Types in the search box, as a person would.</summary>
    public void SetSearch(string? text)
    {
        _search.Text = text ?? "";
        Apply();
    }

    /// <summary>Chooses an asset pack to show: null for all, "" for those in none, or a pack's path.</summary>
    public void SetPackFilter(string? pack)
    {
        int index = _packKeys.FindIndex(key => SameKey(key, pack));
        if (index >= 0) _pack.SelectedIndex = index;
        Apply();
    }

    /// <summary>Shows these characters instead of the library's (null: the library's again).</summary>
    public void SetCharacters(IReadOnlyList<CharacterInfo>? characters)
    {
        _given = characters;
        Refresh();
    }

    /// <summary>Makes this the mate that "Use for this mate" changes.</summary>
    public void ShowFor(MateWindow mate)
    {
        _mate = mate;
        Refresh();
    }

    /// <summary>Fills the list in from the library again.</summary>
    public void Refresh()
    {
        _all = [.. (_given ?? _app.Library.Available)];
        RebuildPacks();
        Apply();
        UpdateActions();
    }

    /// <summary>Says how an install went, and shows what it brought in.</summary>
    public void ShowInstallResult(AssetPackInstallResult result)
    {
        if (result.Success)
        {
            Refresh();
            Say($"Installed {result.Characters.Count} character{(result.Characters.Count == 1 ? "" : "s")} into {result.InstalledPath}.", problem: false);
        }
        else
        {
            Say(result.Error ?? "The asset pack could not be installed.");
        }
    }

    void RebuildPacks()
    {
        string? keep = SelectedPack;
        _packKeys = [null, ""];
        _packLabels = [$"All packs ({_all.Count})", $"Ungrouped ({_all.Count(c => c.Pack == null)})"];
        foreach (var group in _all.Where(c => c.Pack != null)
                     .GroupBy(c => c.Pack!, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(g => PackName(g.First()), StringComparer.OrdinalIgnoreCase))
        {
            _packKeys.Add(group.Key);
            _packLabels.Add($"{PackName(group.First())} ({group.Count()})");
        }

        _filling = true;
        try
        {
            _pack.ItemsSource = _packLabels;
            int index = _packKeys.FindIndex(key => SameKey(key, keep));
            _pack.SelectedIndex = Math.Max(0, index);
        }
        finally
        {
            _filling = false;
        }
    }

    void Apply()
    {
        if (_filling) return;
        string? pack = SelectedPack;
        var words = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _visible = _all.Where(c => InPack(c, pack) && words.All(word => Matches(c, word))).ToList();
        _list.ItemsSource = _visible;
        _count.Text = $"Showing {_visible.Count} of {_all.Count} characters";
        if (_visible.Count == 0 && _all.Count > 0) _status.Text = "Nothing matches that search.";
        else if (_status.Text == "Nothing matches that search.") _status.Text = "";
    }

    static bool InPack(CharacterInfo character, string? pack) =>
        pack == null || (pack.Length == 0 ? character.Pack == null : character.Pack != null && character.Pack.Equals(pack, StringComparison.OrdinalIgnoreCase));

    static bool Matches(CharacterInfo character, string word)
    {
        static bool Has(string? text, string word) => text != null && text.Contains(word, StringComparison.OrdinalIgnoreCase);
        return Has(character.Name, word) || Has(character.Id, word) || Has(character.Pack, word) || Has(character.PackName, word);
    }

    static bool SameKey(string? a, string? b) => a == null ? b == null : b != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);

    static string PackName(CharacterInfo character) =>
        character.PackName is { Length: > 0 } name ? name
        : character.Pack is { Length: > 0 } path ? SpritePackLoader.FriendlyName(path.Split('/')[^1])
        : "General";

    string Badge(CharacterInfo character) =>
        character.Id.Equals(CharacterIds.BuiltIn, StringComparison.OrdinalIgnoreCase) ? "Built-in" : PackName(character);

    Control BuildRow(CharacterInfo? character)
    {
        if (character == null) return new Border();
        var name = new TextBlock
        {
            Text = character.Name,
            Foreground = Ink,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var subtitle = new TextBlock
        {
            Text = Badge(character) + (IsMateCharacter(character) ? "  -  this mate" : ""),
            Foreground = Muted,
            FontSize = 12,
        };
        var stack = new StackPanel { Spacing = 2, Children = { name, subtitle } };
        if (_app.Library.ErrorFor(character.Id) is { } error)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Could not load: " + error,
                Foreground = Warning,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        return new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(8, 6),
            Child = stack,
        };
    }

    bool IsMateCharacter(CharacterInfo character) =>
        _mate is { } mate && mate.Settings.Character.Equals(character.Id, StringComparison.OrdinalIgnoreCase);

    void UpdateActions()
    {
        bool chosen = _list.SelectedItem is CharacterInfo;
        _use.IsEnabled = chosen;
        _add.IsEnabled = chosen;
    }

    void Use()
    {
        if (_list.SelectedItem is not CharacterInfo character) return;
        if ((_mate ?? _app.Mates.FirstOrDefault()) is not { } mate)
        {
            Say("There is no mate to give this character to.");
            return;
        }
        mate.SetCharacter(character.Id);
        Say($"{mate.Character.DisplayName} is now using {character.Name}.", problem: false);
        Refresh();
    }

    void Add()
    {
        if (_list.SelectedItem is not CharacterInfo character) return;
        _app.AddMate(character.Id);
        Say($"Added a new mate: {character.Name}.", problem: false);
        Refresh();
    }

    async void InstallZip()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose an asset pack (.zip)",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Zip files") { Patterns = ["*.zip"] }],
        });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        ShowInstallResult(_app.InstallAssetPackZip(path));
    }

    async void InstallFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose an asset pack folder",
            AllowMultiple = false,
        });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        ShowInstallResult(_app.InstallAssetPackFolder(path));
    }

    void Say(string? message, bool problem = true)
    {
        _status.Text = message ?? "";
        _status.Foreground = problem ? Warning : Muted;
    }

    void Restyle()
    {
        foreach (string key in new[] { "ButtonBackground", "ComboBoxBackground" }) Resources[key] = ButtonFill;
        foreach (string key in new[] { "ButtonBackgroundPointerOver", "ComboBoxBackgroundPointerOver" }) Resources[key] = ButtonHover;
        foreach (string key in new[] { "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver" })
            Resources[key] = AccentDark;
        foreach (string key in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ComboBoxForeground" }) Resources[key] = Ink;
        Resources["ButtonBackgroundPressed"] = Accent;
        Resources["ButtonForegroundPressed"] = Brushes.Black;
    }

    Control CountRow()
    {
        var row = new DockPanel();
        DockPanel.SetDock(_count, Dock.Right);
        row.Children.Add(_count);
        row.Children.Add(new TextBlock { Text = "Search by name, pack or folder; filter by pack.", Foreground = Muted, FontSize = 12 });
        return row;
    }

    static Button Press(string text, Action pressed)
    {
        var button = new Button
        {
            Content = text,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 6),
            Margin = new Thickness(0, 0, 8, 0),
        };
        button.Click += (_, _) => pressed();
        return button;
    }

    static WrapPanel Buttons(params Button[] buttons)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 0, LineSpacing = 8 };
        foreach (var button in buttons) row.Children.Add(button);
        return row;
    }
}
