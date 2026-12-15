using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD;

/// <summary>
/// Етап 0.49 — търсене на команда: поле „Търси команда…“ вдясно на лентата „Любими“ (Ctrl+K, Ctrl+F, FIND).
/// Търси в командите на трите ленти и в общите команди от менюто (Нов, Отвори, Запиши като, Експорт…)
/// по име, латинска команда, описание и група. ↑↓ избор, Enter пуска, Esc затваря; при празно поле —
/// последно ползваните. Enter без резултат подава текста на командния ред (напр. GUIDE, EASY).
/// </summary>
public partial class MainWindow
{
    List<string> recentCmds = new();

    /// <summary>Общи команди от менюто — в търсенето и в „Любими“, без смяна на раздела.</summary>
    void AddGeneral()
    {
        void Add(string name, string cmd, string icon, string tip, Action<FrameworkElement> act)
        {
            var key = Favorites.KeyOf(3, name, cmd);
            if (catalogByKey.ContainsKey(key)) return;
            var it = new CmdItem(new CommandEntry(key, name, cmd, "Общи · Меню", 3, tip), null, (Geometry)FindResource(icon), act);
            catalog.Add(it);
            catalogByKey[key] = it;
        }
        var no = new RoutedEventArgs();
        Add("Нов чертеж", "NEW", "Icon.New", "Нов празен файл (Ctrl+N)", _ => NewDoc());
        Add("Отвори", "OPEN", "Icon.Open", "Отвори .rcad файл (Ctrl+O)", _ => Open());
        Add("Запиши", "SAVE", "Icon.Save", "Запиши файла (Ctrl+S)", _ => Save());
        Add("Запиши като", "SAVEAS", "Icon.SaveAs", "Запиши под ново име", _ => SaveAs_Click(this, no));
        Add("Отвори DXF", "DXFIN", "Icon.Import", "Внос на AutoCAD DXF", _ => OpenDxf());
        Add("Отвори DWG", "DWGIN", "Icon.Import", "Внос на DWG чрез ODA File Converter", _ => OpenDwg());
        Add("Внос на STL", "STLIN", "Icon.Import", "Внеси 3D мрежа (STL, ASCII или binary) като тяло в текущия документ", _ => ImportStl());
        Add("Експорт на 2D чертежа (DXF)", "DXFOUT", "Icon.Export", "Запиши 2D чертежа като DXF (AutoCAD, лазер: текст като линии, слоеве рязане/гравиране)", _ => ExportDxf_Click(this, no));
        Add("Проверка за лазер", "LASERCHECK", "Icon.Fix", "Двойни и застъпени линии, процепи, отворени контури и микро обекти в контурите за рязане — с автоматична поправка", _ => LaserCheckCmd());
        Add("Експорт на 3D модела (STL)", "STLOUT", "Icon.Export", "Запиши 3D модела като STL за 3D печат", _ => ExportStl_Click(this, no));
        Add("Експорт на 3D модела (STEP)", "STEPOUT", "Icon.Export", "Запиши 3D модела като STEP AP214 с точни равнини, цилиндри, конуси, сфери и торове (за друга CAD програма)", _ => ExportStep_Click(this, no));
        Add("Отмени", "UNDO", "Icon.Undo", "Отмени последното действие (Ctrl+Z)", _ => Undo());
        Add("Върни", "REDO", "Icon.Redo", "Върни отмененото (Ctrl+Y)", _ => Redo());
        Add("Избери всичко", "SELECTALL", "Icon.Select", "Избери всички обекти в 2D (Ctrl+A)", _ => SelectAll_Click(this, no));
        Add("Сглобка", "ASM", "Icon.Assembly", "Отвори раздела „Сглобка“", _ => AsmOpen_Click(this, no));
        Add("Лесен режим", "EASY", "Icon.Easy", "Лесен / пълен режим (Ctrl+E)", _ => SetEasyMode(!easyMode));
        Add("Стъпка по стъпка", "GUIDE", "Icon.Guide", "Водач: първи детайл, кутия с капак, плоча с отвори", _ => Guide_Click(this, no));
        Add("Любими", "FAV", "Icon.Star", "Настрой лентата „Любими“", _ => EditFavorites());
        Add("Помощ", "HELP", "Icon.Help", "Команди и клавиши (F1)", _ => Help_Click(this, no));
        Add("За програмата", "ABOUT", "Icon.Info", "Версия, автор, лиценз и контакти", _ => ShowAbout());
        Add("Провери за обновяване", "UPDATE", "Icon.Update", "Има ли нова версия на RadoCAD — сваляне и инсталиране от програмата", async _ => await CheckForUpdates(this, silent: false));
    }

    void TouchRecent(CmdItem it)
    {
        CommandSearch.Touch(recentCmds, it.Entry.Key);
        settings.RecentCommands = recentCmds.ToList();
        settings.Save();
    }

    void InitSearch()
    {
        recentCmds = (settings.RecentCommands ?? new()).Where(catalogByKey.ContainsKey).Take(CommandSearch.MaxRecent).ToList();
        SearchBox.TextChanged += (_, _) => UpdateSearch();
        SearchBox.GotKeyboardFocus += (_, _) => UpdateSearch();
        SearchBox.LostKeyboardFocus += (_, e) => { if (e.NewFocus is not DependencyObject d || !SearchPopup.IsAncestorOf(d) && !SearchList.IsAncestorOf(d)) SearchPopup.IsOpen = false; };
        SearchBox.PreviewKeyDown += SearchBox_PreviewKeyDown;
        SearchList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(SearchList, (DependencyObject)e.OriginalSource) is ListBoxItem { Tag: CmdItem it })
                RunSearchItem(it);
        };
    }

    /// <summary>Ctrl+K / Ctrl+F / FIND — към полето за търсене (показва лентата, ако е скрита).</summary>
    void FocusSearch()
    {
        if (FavBar.Visibility != Visibility.Visible) SetFavBarVisible(true);
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    void UpdateSearch()
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!SearchBox.IsKeyboardFocusWithin) return;
        var q = SearchBox.Text;
        var found = CommandSearch.Search(catalog.Select(c => c.Entry), q, recentCmds);
        SearchList.Items.Clear();
        if (string.IsNullOrWhiteSpace(q))
            SearchList.Items.Add(InfoRow(found.Count > 0 ? "Последно ползвани" : "Пишете име или команда: отвор, болт, HOLE, L, размер…"));
        foreach (var e in found) SearchList.Items.Add(ResultRow(catalogByKey[e.Key]));
        if (found.Count == 0 && !string.IsNullOrWhiteSpace(q))
            SearchList.Items.Add(InfoRow($"Няма такава команда — Enter подава „{q.Trim()}“ на командния ред."));
        SelectFirstResult();
        SearchPopup.IsOpen = true;
    }

    ListBoxItem InfoRow(string text) => new()
    {
        Content = new TextBlock { Text = text, FontSize = 11, Foreground = (Brush)FindResource("CadTextSecondaryBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 380 },
        IsEnabled = false, Focusable = false,
    };

    ListBoxItem ResultRow(CmdItem it)
    {
        var grid = new DockPanel { Width = 400 };
        var group = new TextBlock { Text = it.Entry.Group, FontSize = 11, Foreground = (Brush)FindResource("CadTextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(group, Dock.Right);
        grid.Children.Add(group);
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (it.Icon != null)
            sp.Children.Add(new Path { Data = it.Icon, Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 1.4, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Stroke = (Brush)FindResource("CadTextBrush") });
        sp.Children.Add(new TextBlock { Text = it.Entry.Name, VerticalAlignment = VerticalAlignment.Center });
        if (it.Entry.Cmd.Length > 0)
            sp.Children.Add(new TextBlock { Text = "  " + it.Entry.Cmd, FontFamily = new FontFamily("Consolas"), FontSize = 11, Foreground = (Brush)FindResource("CadTextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        grid.Children.Add(sp);
        var row = new ListBoxItem { Content = grid, Tag = it, Padding = new Thickness(6, 4, 6, 4), ToolTip = it.Entry.Tip.Length > 0 ? it.Entry.Tip : null };
        System.Windows.Automation.AutomationProperties.SetName(row, it.Entry.Name);
        return row;
    }

    void SelectFirstResult()
    {
        SearchList.SelectedItem = SearchList.Items.OfType<ListBoxItem>().FirstOrDefault(r => r.Tag is CmdItem);
    }

    void MoveSearchSelection(int delta)
    {
        var rows = SearchList.Items.OfType<ListBoxItem>().Where(r => r.Tag is CmdItem).ToList();
        if (rows.Count == 0) return;
        int i = rows.IndexOf(SearchList.SelectedItem as ListBoxItem ?? rows[0]);
        i = Math.Clamp(i + delta, 0, rows.Count - 1);
        SearchList.SelectedItem = rows[i];
        SearchList.ScrollIntoView(rows[i]);
    }

    void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: MoveSearchSelection(+1); e.Handled = true; break;
            case Key.Up: MoveSearchSelection(-1); e.Handled = true; break;
            case Key.Escape:
                SearchBox.Clear();
                SearchPopup.IsOpen = false;
                FocusWork();
                e.Handled = true;
                break;
            case Key.Enter:
                e.Handled = true;
                if (SearchList.SelectedItem is ListBoxItem { Tag: CmdItem it }) RunSearchItem(it);
                else if (!string.IsNullOrWhiteSpace(SearchBox.Text))
                {
                    var text = SearchBox.Text.Trim();
                    CloseSearch();
                    ExecuteCommand(text);
                }
                break;
        }
    }

    void RunSearchItem(CmdItem it)
    {
        CloseSearch();
        RunCatalogItem(it, SearchBox);
    }

    void CloseSearch()
    {
        SearchPopup.IsOpen = false;
        SearchBox.Clear();
        FocusWork();
    }

    /// <summary>Фокусът обратно към работното поле на текущия раздел (за да работят клавишите и командният ред).</summary>
    void FocusWork()
    {
        if (Tabs.SelectedIndex == 0) Canvas2D.Focus();
        else Keyboard.Focus(Tabs.SelectedContent as IInputElement ?? this);
        if (Keyboard.FocusedElement == SearchBox) Keyboard.ClearFocus();
    }
}
