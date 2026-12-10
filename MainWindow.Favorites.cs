using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.48 — лента „Любими“ под менюто: Запиши/Отмени/Върни и избраните от потребителя команди.
/// Каталогът се събира сам от трите ленти (2D, 3D, Сглобка) — бутон от „Любими“ избира раздела
/// на командата и вдига Click на нейния бутон, т.е. работи точно като от лентата.
/// Добавяне: ☆ в падащите списъци, десен бутон върху бутон от лентата или FAV (диалог).
/// </summary>
public partial class MainWindow
{
    sealed record CmdItem(CommandEntry Entry, ButtonBase? Button, Geometry? Icon, Action<FrameworkElement>? Action = null);

    readonly List<CmdItem> catalog = new();
    readonly Dictionary<string, CmdItem> catalogByKey = new();
    readonly Dictionary<ButtonBase, CmdItem> catalogByButton = new();
    List<string> favs = new();

    /// <summary>Преди InitializeComponent: звездичките в списъците на лентите питат главния прозорец.</summary>
    void HookFavoriteStars()
    {
        ToolFlyout.IsFavorite = b => catalogByButton.TryGetValue(b, out var it) && favs.Contains(it.Entry.Key);
        ToolFlyout.ToggleFavorite = b => { if (catalogByButton.TryGetValue(b, out var it)) ToggleFav(it); };
    }

    void InitFavorites()
    {
        BuildCatalog();
        favs = Favorites.Normalize(settings.Favorites, catalogByKey.Keys.ToHashSet());
        FavBar.Visibility = settings.ShowFavorites ? Visibility.Visible : Visibility.Collapsed;
        FavMenuItem.IsChecked = settings.ShowFavorites;
        RefreshFavBar();
    }

    // ───────────────────────── Каталог от лентите ─────────────────────────

    void BuildCatalog()
    {
        Walk(Tools2D, 0);
        Walk(Tools3DA, 1);
        Walk(Tools3DB, 1);
        Walk(ToolsAsm, 2);
        AddGeneral();

        void Walk(Panel bar, int tab)
        {
            foreach (var child in bar.Children)
                switch (child)
                {
                    case ToolFlyout f:
                        foreach (var b in f.Items) Add(b, tab, f.Title);
                        AttachFavMenu(f.MainButton, () => f.Current);
                        break;
                    case Button b when b != PickDoneBtn:
                        if (Add(b, tab, "Основни")) AttachFavMenu(b, () => b);
                        break;
                }
        }

        bool Add(ButtonBase b, int tab, string group)
        {
            var tip = b.ToolTip as string;
            if (string.IsNullOrWhiteSpace(tip)) return false;
            var (name, cmd) = ToolFlyout.Split(tip);
            var key = Favorites.KeyOf(tab, name, cmd);
            if (!catalogByKey.TryGetValue(key, out var it))
            {
                var entry = new CommandEntry(key, name, cmd, $"{Favorites.TabNames[tab]} · {group}", tab, tip);
                it = new CmdItem(entry, b, IconOf(b));
                catalog.Add(it);
                catalogByKey[key] = it;
            }
            catalogByButton[b] = it;
            return true;
        }
    }

    static Geometry? IconOf(ButtonBase b) => b.Content switch
    {
        Geometry g => g,
        Path p => p.Data,
        Panel sp => sp.Children.OfType<Path>().FirstOrDefault()?.Data,
        _ => null,
    };

    // ───────────────────────── Изпълнение ─────────────────────────

    /// <summary>Пуска командата както от лентата ѝ: първо нейния раздел, после Click на бутона.</summary>
    void RunCatalogItem(CmdItem it, FrameworkElement origin)
    {
        if (pick3D != Pick3D.None) CancelPick();
        TouchRecent(it);
        if (it.Action != null) { it.Action(origin); return; }
        object target = it.Entry.Tab == AsmTabIndex ? AsmMainTab : Tabs.Items[it.Entry.Tab];
        if (Tabs.SelectedItem != target) Tabs.SelectedItem = target;
        if (Tabs.SelectedItem != target) return; // разделът е недостъпен в момента
        // бутоните, които отварят меню до себе си — менюто да е до бутона в „Любими“
        if (it.Button == AddBtn || it.Button == AsmAddBtn) { OpenAddMenu(origin); return; }
        if (it.Button == RecentBtn) { ShowRecentPopup(origin); return; }
        it.Button?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, it.Button));
    }

    // ───────────────────────── Лентата ─────────────────────────

    void RefreshFavBar()
    {
        FavButtons.Children.Clear();
        if (favs.Count == 0)
        {
            FavButtons.Children.Add(new TextBlock
            {
                Text = "Любими: натиснете ☆ в списъка на лентата или десен бутон върху бутон → „Добави в Любими“.",
                Foreground = (Brush)FindResource("CadTextSecondaryBrush"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
            });
            return;
        }
        foreach (var key in favs)
        {
            var it = catalogByKey[key];
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (it.Icon != null) sp.Children.Add(new Path { Data = it.Icon, Style = (Style)FindResource("RibbonIcon") });
            sp.Children.Add(new TextBlock { Text = it.Entry.Name, Style = (Style)FindResource("RibbonLabel") });
            var btn = new Button
            {
                Style = (Style)FindResource("Tb"), Content = sp,
                ToolTip = $"{it.Entry.Name}{(it.Entry.Cmd.Length > 0 ? $" ({it.Entry.Cmd})" : "")}\nРаздел: {it.Entry.Group}\nДесен бутон — подреди или махни",
            };
            System.Windows.Automation.AutomationProperties.SetName(btn, it.Entry.Name);
            btn.Click += (_, _) => RunCatalogItem(it, btn);
            btn.ContextMenu = FavItemMenu(it);
            FavButtons.Children.Add(btn);
        }
    }

    ContextMenu FavItemMenu(CmdItem it)
    {
        var m = new ContextMenu();
        MenuItem Item(string header, string icon, Action act)
        {
            var mi = new MenuItem { Header = header };
            SetMenuIcon(mi, icon);
            mi.Click += (_, _) => act();
            m.Items.Add(mi);
            return mi;
        }
        int i = favs.IndexOf(it.Entry.Key);
        Item("Наляво", "Icon.MoveUp", () => MoveFav(it, -1)).IsEnabled = i > 0;
        Item("Надясно", "Icon.MoveDown", () => MoveFav(it, +1)).IsEnabled = i < favs.Count - 1;
        Item("Махни от „Любими“", "Icon.Delete", () => ToggleFav(it));
        m.Items.Add(new Separator());
        Item("Настрой „Любими“...", "Icon.Star", () => EditFavorites());
        return m;
    }

    /// <summary>Десен бутон върху бутон от лентата: добави/махни от „Любими“ (за групата — текущата ѝ команда).</summary>
    void AttachFavMenu(ButtonBase host, Func<ButtonBase?> target)
    {
        host.ContextMenu = new ContextMenu();
        host.ContextMenuOpening += (_, e) =>
        {
            var b = target();
            if (b == null || !catalogByButton.TryGetValue(b, out var it)) { e.Handled = true; return; }
            var m = host.ContextMenu!;
            m.Items.Clear();
            bool on = favs.Contains(it.Entry.Key);
            var mi = new MenuItem { Header = on ? $"Махни „{it.Entry.Name}“ от „Любими“" : $"Добави „{it.Entry.Name}“ в „Любими“" };
            SetMenuIcon(mi, "Icon.Star");
            mi.Click += (_, _) => ToggleFav(it);
            m.Items.Add(mi);
            var cfg = new MenuItem { Header = "Настрой „Любими“..." };
            cfg.Click += (_, _) => EditFavorites();
            m.Items.Add(cfg);
        };
    }

    void ToggleFav(CmdItem it)
    {
        bool had = favs.Contains(it.Entry.Key);
        if (!Favorites.Toggle(favs, it.Entry.Key))
        {
            MessageBox.Show(this, $"В „Любими“ има най-много {Favorites.Max} команди — първо махнете някоя.", "Любими");
            return;
        }
        SaveFavs();
        if (!had && !settings.ShowFavorites) SetFavBarVisible(true);
        FavInfo(had ? $"„{it.Entry.Name}“ е махната от „Любими“." : $"„{it.Entry.Name}“ е добавена в „Любими“ (лентата горе).");
    }

    void MoveFav(CmdItem it, int delta)
    {
        Favorites.Move(favs, it.Entry.Key, delta);
        SaveFavs();
    }

    void SaveFavs()
    {
        settings.Favorites = favs.ToList();
        settings.Save();
        RefreshFavBar();
    }

    void FavInfo(string msg)
    {
        if (Tabs.SelectedIndex == 0) Canvas2D.ShowMessage(msg);
        else if (!InAsm) FeatMessage(msg);
        else AsmMessage(msg);
    }

    void SetFavBarVisible(bool on)
    {
        settings.ShowFavorites = on;
        settings.Save();
        FavBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        FavMenuItem.IsChecked = on;
    }

    void FavToggle_Click(object sender, RoutedEventArgs e) => SetFavBarVisible(FavMenuItem.IsChecked);

    void FavEdit_Click(object sender, RoutedEventArgs e) => EditFavorites();

    /// <summary>FAV — диалог: всички команди с отметки, търсене и подредба.</summary>
    void EditFavorites()
    {
        var dlg = new FavoritesDialog(catalog.Select(c => (c.Entry, c.Icon)).ToList(), favs) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        favs = dlg.Result;
        SaveFavs();
        if (!settings.ShowFavorites) SetFavBarVisible(true);
        FavInfo($"„Любими“: {favs.Count} команди.");
    }
}
