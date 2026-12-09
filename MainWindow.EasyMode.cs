using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD;

/// <summary>
/// Етап 0.12 — лесен режим: горе само големите основни бутони (Кутия, Плоча с отвори, Шаблони,
/// Издърпай, Отвор, Фаска, 2D изгледи, Печат); сложните инструменти, слоевете и сглобката се скриват.
/// Изборът се помни в %APPDATA%\RadoCAD\settings.json. В пълен режим всичко е както преди.
/// </summary>
public partial class MainWindow
{
    bool easyMode;
    static readonly HashSet<string> ViewTags = new() { "iso", "top", "front", "right", "fit" };

    void InitEasyMode()
    {
        foreach (var b in EasyMode.Buttons)
        {
            var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var iconKey = b.Command switch
            {
                "BOX" => "Icon.Box",
                "PLATE" => "Icon.Plate",
                "TEMPLATE" => "Icon.Template",
                "PUSH" => "Icon.Extrude",
                "HOLE" => "Icon.Hole",
                "CHAMFER3D" => "Icon.Chamfer",
                "VIEWS" => "Icon.Views",
                "PRINT" => "Icon.Print",
                "DIMS3D" => "Icon.Dimension",
                "CARD" => "Icon.Card",
                "GUIDE" => "Icon.Guide",
                _ => throw new InvalidOperationException($"Няма икона за EASY команда {b.Command}.")
            };
            content.Children.Add(new Path { Data = (Geometry)FindResource(iconKey), Style = (Style)FindResource("EasyIcon") });
            content.Children.Add(new TextBlock { Text = b.Text, Style = (Style)FindResource("EasyLabel") });
            var btn = new Button
            {
                Content = content, ToolTip = b.Tip, MinWidth = 112, MinHeight = 68, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(3),
                Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)), Cursor = System.Windows.Input.Cursors.Hand,
            };
            var cmd = b.Command;
            btn.Click += (_, _) => { if (pick3D != Pick3D.None) CancelPick(); ExecuteCommand(cmd); };
            EasyButtons.Children.Add(btn);
        }
        EasyHintText.Text = EasyMode.Hint;
        SideTabs.SelectionChanged += (_, e) => { if (e.OriginalSource == SideTabs) EasyGuardHiddenTab(); };
        SetEasyMode(settings.EasyMode, save: false);
    }

    void SetEasyMode(bool on, bool save = true)
    {
        easyMode = on;
        if (save) { settings.EasyMode = on; settings.Save(); }
        EasyBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        EasyHint.Visibility = EasyMode.ShowHint(on, settings.EasyHintSeen) ? Visibility.Visible : Visibility.Collapsed;
        EasyMenuItem.IsChecked = on;
        EasyTopBtn.Header = "Лесен режим";
        EasyTopBtn.IsChecked = on;
        if (on && InAsm) Tabs.SelectedIndex = 1;
        ApplyEasyVisibility();
        if (save)
        {
            string msg = on ? "Лесен режим: горе са основните бутони. „Пълен режим“ или Ctrl+E връща всички инструменти." : "Пълен режим: всички инструменти.";
            if (Tabs.SelectedIndex == 1) FeatMessage(msg); else Canvas2D.ShowMessage(msg);
        }
    }

    /// <summary>Скрива/показва лентите според режима. Извиква се и при начало/край на скица (тя иска 2D инструментите).</summary>
    void ApplyEasyVisibility()
    {
        var hidden = easyMode ? Visibility.Collapsed : Visibility.Visible;
        Tools2D.Visibility = easyMode && sketch == null ? Visibility.Collapsed : Visibility.Visible;
        // 3D, първи ред: в лесен режим остават само изгледите (Изометрия, Отгоре, Отпред, Отдясно, Побери)
        foreach (UIElement c in Tools3DA.Children)
        {
            if (c is Button { Tag: string tag } viewButton && ViewTags.Contains(tag))
            {
                viewButton.Visibility = Visibility.Visible;
                Set3DViewButtonMode(viewButton);
            }
            else c.Visibility = hidden;
        }
        // 3D, втори ред: скрит, освен бутоните на текущото щракване — те се управляват сами
        foreach (UIElement c in Tools3DB.Children)
            if (c != PickDoneBtn && c != PushTools) c.Visibility = hidden;
        AsmMainTab.Visibility = hidden;
        AsmMenuItem.Visibility = hidden;
        LayersTab.Visibility = hidden;
        AsmTab.Visibility = hidden;
        if (SideTabs.SelectedItem is TabItem { Visibility: not Visibility.Visible }) SideTabs.SelectedIndex = 0;
    }

    void Set3DViewButtonMode(Button button)
    {
        bool showLabels = easyMode;
        button.Style = (Style)FindResource(showLabels ? "Tb" : "BarButton");
        if (button.Content is not StackPanel content || content.Children.Count < 2 ||
            content.Children[0] is not Path icon || content.Children[1] is not TextBlock label)
            return;

        icon.Style = (Style)FindResource(showLabels ? "RibbonIcon" : "BarIcon");
        label.Visibility = showLabels ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// В лесен режим е отворен скрит раздел (сглобка, слоеве — с команда ASM, LA, бутон „Слоеве“ по време
    /// на скица…): минаваме в пълен режим, за да има заглавие на раздела и път обратно.
    /// </summary>
    void EasyGuardHiddenTab()
    {
        if (!easyMode) return;
        if (Tabs.SelectedItem != AsmMainTab && SideTabs.SelectedItem != LayersTab && SideTabs.SelectedItem != AsmTab) return;
        SetEasyMode(false);
        string msg = "Сглобката и слоевете са в пълния режим — превключих на пълен режим (Ctrl+E = обратно в лесен).";
        if (Tabs.SelectedIndex == 0) Canvas2D.ShowMessage(msg); else if (!InAsm) FeatMessage(msg);
    }

    void EasyToggle_Click(object sender, RoutedEventArgs e) => SetEasyMode(!easyMode);

    void EasyHintClose_Click(object sender, RoutedEventArgs e)
    {
        settings.EasyHintSeen = true;
        settings.Save();
        EasyHint.Visibility = Visibility.Collapsed;
    }
}
