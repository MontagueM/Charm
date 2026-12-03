using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Arithmic;
using Charm.Shared;
using Tiger;
using Tiger.Schema;
using Tiger.Schema.Investment;

namespace Charm;

/// <summary>
/// Interaction logic for GearView.xaml
/// </summary>
public partial class GearView : UserControl, INotifyPropertyChanged
{
    public ConcurrentDictionary<DestinyTraitID, List<InventoryItem>> SortedItems { get; set; } = new();

    private ObservableCollection<Dare_ItemCategory> _itemCategories = new();
    public ObservableCollection<Dare_ItemCategory> ItemCategories
    {
        get => _itemCategories;
        set
        {
            if (_itemCategories != value)
            {
                _itemCategories = value;
                OnPropertyChanged(nameof(ItemCategories));
            }
        }
    }

    private ObservableCollection<Gear_ItemEntry> _selectedItems = new();
    public ObservableCollection<Gear_ItemEntry> SelectedItems
    {
        get => _selectedItems;
        set
        {
            if (_selectedItems != value)
            {
                _selectedItems = value;
                OnPropertyChanged(nameof(SelectedItems));
            }
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;
    protected virtual void OnPropertyChanged(string propName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }

    private DestinyTraitID? TypeFilter = null;
    private DestinyTierType? RarityFilter = null;
    private List<DestinyTraitID>? ReleaseFilter = null;

    private const uint DefaultShaderApiHash = 2325217837;
    public APIPlugItem DefaultShader { get; set; }

    public GearView()
    {
        //#if DEBUG
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Critical;
        //#endif

        InitializeComponent();
        MouseMove += DareView2_MouseMove;
        Categories.CustomNextButton = NextPage;
        Categories.CustomPrevButton = PreviousPage;
        SelectedItemsList.Items = SelectedItems;

        // By default, DisplayItems only gets called if the whole collection is reassigned
        // These trigger if something in the collection changes (add/remove), which will call DisplayItems.
        SelectedItems.CollectionChanged += (s, e) =>
        {
            if (e.OldItems is not null)
            {
                foreach (Gear_ItemEntry removed in e.OldItems)
                {
                    removed.ResetOverrideShader();
                }
            }

            SelectedItemsList.DisplayItems();
        };
        ItemCategories.CollectionChanged += (s, e) => Categories.DisplayItems();
        CharacterImport.CharacterChosen += CharacterImport_CharacterChosen;
    }

    private void UserControl_Loaded(object sender, System.Windows.RoutedEventArgs e)
    {
        this.DataContext = this;
        Focusable = true;
        Focus();

        if (IRenderer.CanUseFullRenderer())
            Multi3DButton.Visibility = Visibility.Visible;

        if (ConfigSubsystem.Get().GetExportAnimations())
            ExportAnimationsButton.Visibility = Visibility.Visible;

        if (Strategy.IsLatest())
            ImportCharacterButton.Visibility = Visibility.Visible;

#if DEBUG
        DareViewDevPanel.Visibility = Visibility.Visible;
#endif
    }

    public async void LoadContent()
    {
        MainWindow.Progress.SetProgressStage("Loading Investment Items", bHideBar: true);

        await LoadApiList();
        CreateFilterOptions();
    }

    private void CreateFilterOptions()
    {
        int boxWidth = 200;

        List<ComboBoxItem> types = new();
        ComboBoxControl presets = new();
        presets.Text = "Type";
        presets.TextFontSize = 16;
        foreach (var type in SortedItems.Keys.Where(x => x.ToString().StartsWith("item_")))
        {
            types.Add(new()
            {
                Content = type.GetEnumDescription(),
                Tag = type,
                FontSize = 10
            });
        }

        types = types.OrderBy(x => x.Content as string).ToList();
        types.Insert(0, new() { Content = "All", FontSize = 10 });
        //types.Insert(1, new() { Content = "Featured", Tag = DestinyTraitID.item_featured, FontSize = 10 });
        presets.Box.ItemsSource = types;

        if (presets.Box.SelectedIndex == -1)
        {
            presets.Box.SelectedIndex = 0;
        }
        presets.Box.MinWidth = boxWidth;
        presets.Box.SelectionChanged += Filters_OnSelectionChanged;

        FilterOptions.Children.Add(presets);

        //--------------------------------------------

        List<ComboBoxItem> rarities = new();
        ComboBoxControl rarity_presets = new();
        rarity_presets.Text = "Rarity";
        rarity_presets.TextFontSize = 16;

        var values = Enum.GetValues(typeof(DestinyTierType)).Cast<DestinyTierType>().ToList();
        foreach (var rarity in values.Where(x => x != DestinyTierType.Unknown))
        {
            rarities.Add(new()
            {
                Content = rarity.GetEnumDescription(),
                Tag = rarity,
                FontSize = 10
            });
        }

        rarities.Insert(0, new() { Content = "All", FontSize = 10 });
        rarity_presets.Box.ItemsSource = rarities;

        if (rarity_presets.Box.SelectedIndex == -1)
        {
            rarity_presets.Box.SelectedIndex = 0;
        }
        rarity_presets.Box.MinWidth = boxWidth;
        rarity_presets.Box.SelectionChanged += RarityFilters_OnSelectionChanged;
        FilterOptions.Children.Add(rarity_presets);

        //--------------------------------------------

        List<ComboBoxItem> releases = new();
        ComboBoxControl release_presets = new();
        release_presets.Text = "Release";
        release_presets.TextFontSize = 14;

        // Groups duplicate EnumDescriptions into one combobox item
        // No more seperate items for "main release, release season" releases
        foreach (var typeGroup in SortedItems.Keys
            .Where(x => x.ToString().Contains("releases"))
            .GroupBy(x => x.GetEnumDescription()))
        {
            releases.Add(new()
            {
                Content = typeGroup.Key,
                Tag = typeGroup.Select(x => x).ToList(),
                FontSize = 10
            });
        }

        releases = releases.OrderBy(x => (((List<DestinyTraitID>)x.Tag).First()).ToString().Split("releases_v")[1].Split("_")[0]).ToList();
        releases.Insert(0, new() { Content = "All", FontSize = 10 });
        release_presets.Box.ItemsSource = releases;

        if (release_presets.Box.SelectedIndex == -1)
            release_presets.Box.SelectedIndex = 0;

        release_presets.Box.MinWidth = boxWidth;
        release_presets.Box.SelectionChanged += ReleaseFilters_OnSelectionChanged;
        FilterOptions.Children.Add(release_presets);
    }

    private readonly object _sortLock = new();
    private async Task LoadApiList(bool loadAll = false)
    {
        ItemCategories.Clear();
        List<InventoryItem> inventoryItems = (await Investment.Get().GetInventoryItems()).ToList();
        MainWindow.Progress.CompleteStage();

        List<string> mapStages = Enumerable.Range(1, inventoryItems.Count).Select(i => $"Loading {i}/{inventoryItems.Count}").ToList();
        MainWindow.Progress.SetProgressStages(mapStages, false);

        // dont see a point in supporting d1 for this
        if (DefaultShader is null && !Strategy.IsD1())
            DefaultShader = new(Investment.Get().GetInventoryItem(new TigerHash(DefaultShaderApiHash)));

        await Parallel.ForEachAsync(inventoryItems, async (item, ct) =>
        {
            string name = item.Name;
            string? type_string = item.Type;
            type_string ??= "";
            if ((ShouldAddToList(item) && item.Name != string.Empty) || loadAll)
            {
                lock (_sortLock)
                {
                    if (!item.ItemTraits.Any() || item.ItemTraits.Contains(DestinyTraitID.item_other))
                    {
                        if (!SortedItems.ContainsKey(DestinyTraitID.item_other))
                            SortedItems[DestinyTraitID.item_other] = new List<InventoryItem>();
                        SortedItems[DestinyTraitID.item_other].Add(item);
                    }

                    foreach (var trait in item.ItemTraits)
                    {
                        if (trait == DestinyTraitID.item_engram)
                            continue;
                        var _trait = trait;
                        if (item.Type == "Trace Rifle" && _trait == DestinyTraitID.item_weapon_auto_rifle) // bungo pls fix
                            _trait = DestinyTraitID.item_weapon_trace_rifle;

                        if (!SortedItems.ContainsKey(_trait))
                            SortedItems[_trait] = new List<InventoryItem>();

                        SortedItems[_trait].Add(item);
                    }
                }
            }
            MainWindow.Progress.CompleteStage();
        });

        foreach ((var trait, var items) in SortedItems.OrderBy(x => x.Key.GetEnumDescription()).Where(x => x.Value.Count != 0))
        {
            var orderedItems = new ObservableCollection<Gear_ItemEntry>(
                    items.DistinctBy(x => x.ApiHash)
                    .Select(x => new Gear_ItemEntry(x, DefaultShader))
                    .OrderByDescending(x => x.Item.GetItemIndex())
                    .OrderByDescending(x => x.Item.GetItemRarity()));

            ItemCategories.Add(new Dare_ItemCategory
            {
                CategoryName = trait.GetEnumDescription(),
                CategoryType = trait,
                ItemsPerPage = 24,
                Items = orderedItems,
                CategoryAmount = orderedItems.Count
            });
        }
        Categories.Items = ItemCategories.Where(x => x.CategoryType.ToString().StartsWith("item_"));
    }

    private void RefreshItemList()
    {
        if (ItemCategories is null || ItemCategories.Count == 0)
            return;

        List<Dare_ItemCategory> curItems = new(ItemCategories.ToList());
        List<Dare_ItemCategory> itemCategories = new();
        string searchStr = SearchBox.Text;

        foreach (var item in curItems)
        {
            if (TypeFilter is not null && item.CategoryType != TypeFilter)
                continue;

            Dare_ItemCategory newItem = new()
            {
                CategoryName = item.CategoryName,
                CategoryType = item.CategoryType
            };

            if (TypeFilter is not null) // if we're filtering by type, display more items since there will be only one category
                newItem.ItemsPerPage = 72;

            if (searchStr is not null && searchStr != string.Empty)
            {
                newItem.Items = new ObservableCollection<Gear_ItemEntry>(item.Items
                .Where(x => x.Item.Name.Contains(searchStr, StringComparison.InvariantCultureIgnoreCase)
                            || x.Item.Type.Contains(searchStr, StringComparison.InvariantCultureIgnoreCase)
                            || x.Item.Parent?.Name.Contains(searchStr, StringComparison.InvariantCultureIgnoreCase) == true
                            || $"{x.GearItem.Hash}" == searchStr));
            }
            else
                newItem.Items = item.Items;

            if (RarityFilter is not null)
                newItem.Items = new ObservableCollection<Gear_ItemEntry>(newItem.Items.Where(x => x.Item.GetItemRarity() == RarityFilter));

            if (ReleaseFilter is not null)
                newItem.Items = new ObservableCollection<Gear_ItemEntry>(newItem.Items.Where(x => x.Item.ItemTraits.Any(trait => ReleaseFilter.Contains(trait))));

            if (newItem.Items.Count != 0)
                itemCategories.Add(newItem);
        }
        if (itemCategories.Count == 1)
            itemCategories.First().ItemsPerPage = 72;

        Categories.Items = itemCategories.Where(x => x.CategoryType.ToString().StartsWith("item_"));
    }

    private void SelectedDareEntry_Click(object sender, RoutedEventArgs e)
    {
        var element = (sender as FrameworkElement);
        Gear_ItemEntry apiItem = element.DataContext as Gear_ItemEntry;
        if (SelectedItems.Contains(apiItem) && !apiItem.IsNewlyAdded) // Using IsNewlyAdded just to stop multi-clicking 
        {
            apiItem.IsNewlyAdded = true;

            UIHelper.AnimateSlide((UIElement)UIHelper.GetParentAtDepth(element, 2),
                0.1f, new(25, 0), new(0, 0), easing: new QuadraticEase { EasingMode = EasingMode.EaseInOut });

            UIHelper.AnimateFade((UIElement)UIHelper.GetParentAtDepth(element, 2), 0.1f, 0f, 1f, completed: async (s, e) =>
            {
                await Task.Delay(100);
                SelectedItems.Remove(apiItem);
            });
        }
    }

    private void DareEntry_Click(object sender, RoutedEventArgs e)
    {
        Gear_ItemEntry apiItem = (sender as FrameworkElement).DataContext as Gear_ItemEntry;
        if (!SelectedItems.Contains(apiItem))
        {
            apiItem.IsNewlyAdded = true;
            SelectedItems.Add(apiItem);
        }
    }

    private Point _dragStart;
    private void DareEntry_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
    }

    private void DareEntry_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || Strategy.IsD1())
            return;

        Point pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var element = (FrameworkElement)sender;
        if (element.DataContext is Gear_ItemEntry entry && entry.Item.IsShader)
        {
            Window dragVisual = CreateDragVisual(entry);
            GiveFeedbackEventHandler followCursor = (s, args) =>
            {
                MoveDragVisual(dragVisual);
                dragVisual.Opacity = args.Effects == DragDropEffects.None ? 0.35 : 1.0;
            };
            element.GiveFeedback += followCursor;

            try
            {
                MoveDragVisual(dragVisual);
                dragVisual.Show();
                DragDrop.DoDragDrop(element, new DataObject(typeof(Gear_ItemEntry), entry), DragDropEffects.Copy);
            }
            finally
            {
                element.GiveFeedback -= followCursor;
                dragVisual.Close();
            }
            e.Handled = true;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    private const int DragVisualSize = 64;

    private Window CreateDragVisual(Gear_ItemEntry entry)
    {
        var icon = new ContentControl
        {
            Width = DragVisualSize,
            Height = DragVisualSize,
            Content = entry.GearItem,
            ContentTemplate = (DataTemplate)FindResource("OverrideShaderTemplate"),
        };

        var frame = new Border
        {
            Child = icon,
            Background = new SolidColorBrush(Color.FromArgb(0xAA, 0x1B, 0x1C, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Opacity = 0.9,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.6 },
            Margin = new Thickness(8), // for the shadow
        };

        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            Content = frame,
            IsHitTestVisible = false,
        };

        window.SourceInitialized += (s, e) =>
        {
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        };
        return window;
    }

    private void MoveDragVisual(Window window)
    {
        if (!GetCursorPos(out POINT p))
            return;

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        window.Left = p.X / dpi.DpiScaleX + 6;
        window.Top = p.Y / dpi.DpiScaleY + 6;
    }

    private void SelectedEntry_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !Strategy.IsD1() && (sender as FrameworkElement)?.DataContext is Gear_ItemEntry target && target.CanOverrideShader
            && e.Data.GetDataPresent(typeof(Gear_ItemEntry))
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void SelectedEntry_Drop(object sender, DragEventArgs e)
    {
        if (Strategy.IsD1() || (sender as FrameworkElement)?.DataContext is not Gear_ItemEntry target || !target.CanOverrideShader
            || e.Data.GetData(typeof(Gear_ItemEntry)) is not Gear_ItemEntry shader || !shader.Item.IsShader)
            return;

        target.OverrideShader = shader.GearItem;
        e.Handled = true;
    }

    private void DareSelectedEntry_Loaded(object sender, RoutedEventArgs e)
    {
        var element = (sender as FrameworkElement);
        Gear_ItemEntry apiItem = element.DataContext as Gear_ItemEntry;
        if (apiItem is null)
            return;

        if (apiItem.IsNewlyAdded)
        {
            UIHelper.AnimateSlide(element, 0.15f, new(0, 0), new(-15, 0));
            UIHelper.AnimateFade(element, 0.15f, completed: (s, e) =>
            {
                apiItem.IsNewlyAdded = false; // reset newly added state when the item is loaded
            });
        }
    }

    private void APIItem_View(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Strategy.IsD1())
            return;

        e.Handled = true;
        Gear_ItemEntry apiItem = (sender as FrameworkElement).DataContext as Gear_ItemEntry;

        if (Keyboard.IsKeyDown(Key.LeftCtrl) && IRenderer.CanUseFullRenderer())
        {
            var item = apiItem.Item;
            if ((apiItem.Item.Type is "Artifact" or "Seasonal Artifact"))// && curItem.TagData.Unk28.GetValue(curItem.GetReader()) is S808073C5 gearSet)
            {
                item = Investment.Get().GetInventoryItem(apiItem.Item.GetItemIndex() + 1);
                item.Name = apiItem.Item.Name;
            }
            if (item.ArtArrangementIndex == -1)
            {
                NotificationBanner notify = new()
                {
                    Icon = "⚠",
                    Title = "CANNOT PREVIEW ITEM",
                    Description = $"The selected item does not have a 3D model to preview.",
                    Style = NotificationBanner.PopupStyle.Warning
                };
                notify.Show();
                return;
            }

            if (!MainWindow.Current.SetCurrentTab($"{apiItem.Item.Name} {apiItem.Item.GetItemIndex()} - 3D"))
            {
                var renderer = IRenderer.CreateRenderer(nameof(GearView));
                MainWindow.Current.MakeNewTab($"{apiItem.Item.Name} {apiItem.Item.GetItemIndex()} - 3D", renderer as UserControl);
                MainWindow.Current.SetNewestTabSelected();

                LoadWithShaderOverrides(new[] { apiItem }, () => renderer.LoadInvestmentItem(item));
            }
            return;
        }

        ItemView apiItemView = new(apiItem.Item);
        MainWindow.Current.MakeNewTab($"{apiItem.Item.Name} {apiItem.Item.GetItemIndex()}", apiItemView);
        MainWindow.Current.SetNewestTabSelected();
    }

    private void Multi3DItemView(object sender, RoutedEventArgs e)
    {
        if (!IRenderer.CanUseFullRenderer())
            return;

        if (SelectedItems.Count == 0)
        {
            NotificationBanner notify = new()
            {
                Icon = "⚠",
                Title = "NOTHING TO VIEW!",
                Description = $"Select some items, you silly goose!",
                Style = NotificationBanner.PopupStyle.Warning
            };
            notify.Show();
            return;
        }

        List<InventoryItem> items = new();
        foreach (var item in SelectedItems.Select(x => x.Item))
        {
            var curItem = item;
            if ((item.Type is "Artifact" or "Seasonal Artifact"))// && curItem.TagData.Unk28.GetValue(curItem.GetReader()) is S808073C5 gearSet)
            {
                curItem = Investment.Get().GetInventoryItem(item.GetItemIndex() + 1);
                curItem.Name = item.Name;
            }

            items.Add(item);
        }

        if (!MainWindow.Current.SetCurrentTab($"Gear 3D MultiView"))
        {
            var renderer = IRenderer.CreateRenderer(nameof(GearView));
            MainWindow.Current.MakeNewTab($"Gear 3D MultiView", renderer as UserControl);
            MainWindow.Current.SetNewestTabSelected();
            LoadWithShaderOverrides(SelectedItems, () => renderer.LoadInvestmentItems(items));
        }
    }

    private static void LoadWithShaderOverrides(IEnumerable<Gear_ItemEntry> entries, Action load)
    {
        List<Gear_ItemEntry> list = entries.ToList();
        try
        {
            foreach (var entry in list)
            {
                entry.Item.OverrideShader = entry.ExportShader;
            }
            load();
        }
        finally
        {
            foreach (var entry in list)
            {
                entry.Item.OverrideShader = null;
            }
        }
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedItems.Count == 0)
        {
            NotificationBanner notify = new()
            {
                Icon = "⚠",
                Title = "NOTHING TO EXPORT!",
                Description = $"Select some items to export, you silly goose!",
                Style = NotificationBanner.PopupStyle.Warning
            };
            notify.Show();
            return;
        }

        List<string> apiStages = SelectedItems.Select((_, i) => $"Exporting {SelectedItems[i].Item.Name} ({i + 1}/{SelectedItems.Count})").ToList();
        ConfigSubsystem config = TigerInstance.GetSubsystem<ConfigSubsystem>();
        string savePath = config.GetExportSavePath();
        bool aggregateOutput = (bool)AggregateOutputButton.IsChecked;
        var exportAnims = ExportAnimationsButton.IsChecked ?? false;

        if (aggregateOutput && SelectedItems.Any(x => !x.Item.IsShader))
            savePath = CreateNextOutputFolder(config.GetExportSavePath());

        MainWindow.Progress.SetProgressStages(apiStages);
        Task.Run(() =>
        {
            var dupNames = new HashSet<string>();
            SelectedItems.ToList().ForEach(item =>
            {
                var curItem = item.Item;
                // GearSet was removed from artifacts in EoF, for some reason?
                // THIS IS A VERY HACK SOLUTION, just get the next item in the inventory items list lol
                if ((curItem.Type is "Artifact" or "Seasonal Artifact"))// && curItem.TagData.Unk28.GetValue(curItem.GetReader()) is S808073C5 gearSet)
                {
                    curItem = Investment.Get().GetInventoryItem(curItem.GetItemIndex() + 1);
                    curItem.Name = item.Item.Name;
                    //if (gearSet.ItemList.Count != 0)
                    //{
                    //    curItem = Investment.Get().GetInventoryItem(gearSet.ItemList.First().ItemIndex);
                    //    curItem.Name = item.Item.Name;
                    //}
                }

                curItem.OverrideShader = item.ExportShader;

                if (!dupNames.Add(curItem.Name))
                    curItem.Name += $" {curItem.ApiHash}";

                if (curItem.IsEmote || curItem.IsFinisher)
                {
                    Investment.Get().ExportEmote(curItem, savePath, aggregateOutput, curItem.IsFinisher);
                }
                else if (curItem.ArtArrangementIndex != -1)
                {
                    // if has a model
                    Investment.Get().ExportInventoryItem(curItem, savePath, aggregateOutput, exportAnims);
                }
                else if (curItem.IsShader)
                {
                    // shader
                    string itemName = Helpers.SanitizeString(curItem.Name);
                    string savePath = config.GetExportSavePath(); // need to set again here
                    savePath += $"/{itemName}";
                    Directory.CreateDirectory(savePath);
                    Directory.CreateDirectory(savePath + "/Textures");
                    Investment.Get().ExportShader(curItem, savePath, itemName, config.GetOutputTextureFormat());
                }
                else
                {
                    Log.Error($"Can't export item '{curItem.Name}' because it has no exportable data or isn't a Shader.");
                }
                MainWindow.Progress.CompleteStage();
            });

            Dispatcher.Invoke(() =>
            {
                NotificationBanner notify = new()
                {
                    Icon = "☑️",
                    Title = "EXPORT COMPLETE",
                    Description = $"Exported " +
                    $"{(SelectedItems.Count == 1 ? $"{SelectedItems.First().Item.Name}" : $"{SelectedItems.Count} items")}" +
                    $" to \"{config.GetExportSavePath()}\"",
                    Style = NotificationBanner.PopupStyle.Information
                };
                notify.Show();
            });
        });
    }

    private void OpenOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        ConfigSubsystem config = TigerInstance.GetSubsystem<ConfigSubsystem>();
        Process.Start("explorer.exe", config.GetExportSavePath());
    }


    private bool _isClearing = false;
    private async void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClearing) return;
        _isClearing = true;

        var items = SelectedItemsList.CurrentPageItems.Where(x => !x.IsPlaceholder).ToList();
        foreach (var item in items)
        {
            var element = SelectedItemsList.ItemList.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
            if (!item.IsNewlyAdded) // Using IsNewlyAdded just to stop multi-clicking 
            {
                item.IsNewlyAdded = false;

                UIHelper.AnimateSlide(element, 0.1f, new(25, 0), new(0, 0), easing: new QuadraticEase { EasingMode = EasingMode.EaseInOut });

                UIHelper.AnimateFade(element, 0.1f, 0f, 1f);
            }
            await Task.Delay(50);
        }

        foreach (Gear_ItemEntry removed in SelectedItems)
        {
            removed.ResetOverrideShader();
        }

        SelectedItems.Clear();
        _isClearing = false;
    }

    private DispatcherTimer _searchDebounceTimer;
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_searchDebounceTimer == null)
        {
            _searchDebounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _searchDebounceTimer.Tick += (s, args) =>
            {
                _searchDebounceTimer.Stop();
                RefreshItemList();
            };
        }

        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void Filters_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (((sender as ComboBox).SelectedItem as ComboBoxItem).Tag is not null)
            TypeFilter = (DestinyTraitID)((sender as ComboBox).SelectedItem as ComboBoxItem).Tag;
        else
            TypeFilter = null;

        RefreshItemList();
    }

    private void RarityFilters_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (((sender as ComboBox).SelectedItem as ComboBoxItem).Tag is not null)
            RarityFilter = (DestinyTierType)((sender as ComboBox).SelectedItem as ComboBoxItem).Tag;
        else
            RarityFilter = null;

        RefreshItemList();
    }

    private void ReleaseFilters_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selectedItem = (sender as ComboBox).SelectedItem as ComboBoxItem;
        if (selectedItem?.Tag is List<DestinyTraitID> selectedTraitIDs)
            ReleaseFilter = selectedTraitIDs;
        else
            ReleaseFilter = null;

        if (ReleaseFilter?.FirstOrDefault().GetEnumDescription() == "Renegades")
            RenegadesDisclaimer.Visibility = Visibility.Visible;
        else
            RenegadesDisclaimer.Visibility = Visibility.Collapsed;


        RefreshItemList();
    }

    public static IEnumerable<InputBlock>? NoTooltipInputs() => Enumerable.Empty<InputBlock>();
    public static string? DefaultShaderDescription(InventoryItem shader) =>
        shader.ApiHash == DefaultShaderApiHash
            ? "Drag and drop a shader onto this item to override its shader.\nClick to reset it to default."
            : null;
    private void OverrideShader_Click(object sender, RoutedEventArgs e)
    {
        FrameworkElement button = (FrameworkElement)sender;
        if ((button.Parent as FrameworkElement)?.DataContext is Gear_ItemEntry entry)
        {
            entry.ResetOverrideShader();

            if (button.DataContext is APIPlugItem shader && shader.Item is not null)
            {
                MainWindow.Current.ToolTip.ClearTooltip();
                MainWindow.Current.ToolTip.MakeTooltip(shader.Item, shader.ParentSocketStyle, NoTooltipInputs, DefaultShaderDescription(shader.Item));
            }
        }

        e.Handled = true;
    }

    private void UserControl_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            Categories.SelectNextPage();
        }

        if (e.Key == Key.Up)
        {
            Categories.SelectPreviousPage();
        }
    }

    private async void ExportAllShaders(object sender, RoutedEventArgs e)
    {
        ConfigSubsystem config = TigerInstance.GetSubsystem<ConfigSubsystem>();
        string basePath = $"{config.GetExportSavePath()}/AllShaders/";

        var allShaders = Investment.Get()
            .GetInventoryItemsUnloaded()
            .Where(x => x.IsShader)
            .DistinctBy(x => x.Name)
            .ToList();

        List<string> stages = allShaders
            .Select((s, i) => $"Exporting {s.Name} ({i + 1}/{allShaders.Count})")
            .ToList();

        MainWindow.Progress.SetProgressStages(stages, false);

        var semaphore = new SemaphoreSlim(Environment.ProcessorCount);
        var tasks = allShaders.Select(async item =>
        {
            await semaphore.WaitAsync();
            try
            {
                string itemName = Helpers.SanitizeString(item.Name);
                string savePath = Path.Combine(basePath, itemName);

                // gonna skip already existing so new shaders can be exported quicker
                if (!Directory.Exists(savePath))
                {
                    await Task.Run(() =>
                    {
                        Investment.Get().ExportShader(item, savePath, itemName, config.GetOutputTextureFormat());
                    });
                }

                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    MainWindow.Progress.CompleteStage();
                });
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private async void LoadAllItems(object sender, RoutedEventArgs e)
    {
        bool loadAll = (sender as ToggleButton)?.IsChecked ?? false;
        await LoadApiList(loadAll);
    }

    private static ConcurrentDictionary<uint, bool> _added = new();
    public static bool ShouldAddToList(InventoryItem item)
    {
        if (_added.ContainsKey(item.ApiHash))
            return true;

        //var blacklist = new HashSet<DestinyTraitID>
        //{
        //    DestinyTraitID.item_emote,
        //    DestinyTraitID.item_finisher,
        //};

        // TODO: Add emote fx mesh exporting
        var whitelist = new HashSet<DestinyTraitID>
        {
            DestinyTraitID.item_shader,
            DestinyTraitID.item_ghost_hologram,
            DestinyTraitID.item_emote,
            DestinyTraitID.item_finisher,
        };

        //if (item.ItemTraits.Any(blacklist.Contains))
        //    return false;

        // Gearset was removed on Artifacts in EoF for some reason, so the next best hacky solution is to:
        // 1: Check if the items InventoryBucket is the Seasonal Artifacts bucket
        // 2: Get the item next to it in the inventory items list and check if it has a model
        // 3: Profit?
        bool canAdd = (!Strategy.IsD1() && (item.TagData.BucketTypeIndex == 42 && Investment.Get().GetInventoryItem(item.GetItemIndex() + 1).ArtArrangementIndex != -1)) // && item.TagData.Unk28.GetValue(item.GetReader()) is S808073C5)
            || item.ArtArrangementIndex != -1
            || item.ItemTraits.Any(trait => whitelist.Contains(trait));

        if (canAdd)
            _added.TryAdd(item.ApiHash, true);

        return canAdd;
    }

    // For aggregated outputs
    public static string CreateNextOutputFolder(string baseDirectory)
    {
        string[] existingFolders = Directory.GetDirectories(baseDirectory, "GearOutput*");
        int maxNumber = 0;

        Regex regex = new(@"GearOutput(\d+)$");
        foreach (string folder in existingFolders)
        {
            Match match = regex.Match(Path.GetFileName(folder));
            if (match.Success)
            {
                int folderNumber = int.Parse(match.Groups[1].Value);
                if (folderNumber > maxNumber)
                {
                    maxNumber = folderNumber;
                }
            }
        }

        int nextNumber = maxNumber + 1;
        string newFolderName = $"GearOutput{nextNumber}";
        string newFolderPath = Path.Combine(baseDirectory, newFolderName);
        Directory.CreateDirectory(newFolderPath);

        return newFolderPath;
    }

    private void DareView2_MouseMove(object sender, MouseEventArgs e)
    {
        if (!ConfigSubsystem.Get().GetMotionEffects())
            return;

        var group = UIHelper.EnsureTransformGroup(MainGrid);
        var translate = UIHelper.GetOrAddTransform<TranslateTransform>(group);

        float x = -7f / (float)MainWindow.Current.ActualWidth;
        float y = -7f / (float)MainWindow.Current.ActualHeight;
        Point position = Mouse.GetPosition(this);

        translate.X = (int)Math.Round(position.X * x);
        translate.Y = (int)Math.Round(position.Y * y);
    }

    #region Character import

    private void ImportCharacter_Click(object sender, RoutedEventArgs e)
    {
        if (ItemCategories.Count == 0)
        {
            new NotificationBanner
            {
                Icon = "⚠️",
                Title = "Still Loading",
                Description = "Wait for the gear list to finish loading before importing a character.",
                Style = NotificationBanner.PopupStyle.Warning
            }.Show();
            return;
        }

        CharacterImport.Open();
    }

    private void CharacterImport_CharacterChosen(Bungie.BungieCharacter character)
    {
        var entries = ItemCategories
            .SelectMany(c => c.Items)
            .GroupBy(x => x.Item.ApiHash)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var removed in SelectedItems)
        {
            removed.ResetOverrideShader();
        }

        SelectedItems.Clear();

        int added = 0;
        List<uint> missing = new();

        foreach (var equipped in character.Equipment)
        {
            if (!CharacterImport.ShouldImport(equipped.BucketHash))
                continue;

            InventoryItem? baseItem = Investment.Get().TryGetInventoryItem(new TigerHash(equipped.ItemHash));
            if (baseItem is null)
            {
                missing.Add(equipped.ItemHash);
                continue;
            }

            InventoryItem? model = ResolveImportedAppearance(equipped, baseItem);
            if (model is null)
                continue;

            if (!entries.TryGetValue(model.ApiHash, out Gear_ItemEntry? entry))
                entry = new Gear_ItemEntry(model, DefaultShader);

            if (!SelectedItems.Contains(entry))
            {
                entry.IsNewlyAdded = true;
                SelectedItems.Add(entry);
                added++;
            }

            InventoryItem? shader = equipped.PlugHashes
                .Select(h => Investment.Get().TryGetInventoryItem(new TigerHash(h)))
                .FirstOrDefault(i => i is not null && i.IsShader);

            if (shader is not null && shader.ApiHash != DefaultShaderApiHash && entry.CanOverrideShader)
                entry.OverrideShader = new APIPlugItem(shader);
        }

        string who = $"{character.ClassType} ({character.Membership.DisplayName})";
        Log.Info($"Character import: {who}, added {added} items, {missing.Count} missing locally: {string.Join(", ", missing)}");

        new NotificationBanner
        {
            Icon = missing.Count == 0 ? "☑️" : "⚠️",
            Title = "Character Imported",
            Description = missing.Count == 0
                ? $"Added {added} items from {who}."
                : $"Added {added} items from {who}. {missing.Count} equipped item(s) aren't in your game files (they may be newer than your install).",
            Style = missing.Count == 0 ? NotificationBanner.PopupStyle.Information : NotificationBanner.PopupStyle.Warning
        }.Show();
    }


    private static InventoryItem? ResolveImportedAppearance(Bungie.BungieEquippedItem equipped, InventoryItem baseItem)
    {
        IEnumerable<InventoryItem?> candidates = equipped.PlugHashes
            .Select(h => Investment.Get().TryGetInventoryItem(new TigerHash(h)))
            .Where(i => i is not null && i.IsOrnament)
            .Prepend(equipped.OverrideStyleItemHash is uint style and not 0
                ? Investment.Get().TryGetInventoryItem(new TigerHash(style))
                : null)
            .Append(baseItem);

        return candidates.FirstOrDefault(i => i is not null
            && !i.IsShader && !i.IsEmote && !i.IsFinisher
            && ShouldAddToList(i));
    }

    #endregion

    private void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        PopupBanner about = new()
        {
            DarkenBackground = true,
            //Icon = "❓",
            Title = $"CHARM GEAR VIEWER",
            Subtitle = "View and Export Player Gear!",
            Description = "You may already be familar with the old DARE, but if you're not, DARE used to be a program used to rip gear models/shaders from the Bungie API." +
            "\n\nThis is it's spiritual successor. Charm rips player gear directly from the game files, which means you can rip even if the API is down or you are offline." +
            "\n\n• Use the search bar to look for specific items and/or the drop downs to filter them." +
            "\n• Clicking an items icon will add it to the export list on the right side." +
            "\n• You can Shift+Click to skip to the start/end of a category, or Ctrl+Click to skip 1/4." +
            "\n• Holding Shift before hovering over an item will show its API hash next to its type.",
            Style = PopupBanner.PopupStyle.Information
        };
        if (Strategy.IsLatest())
            about.IconImage = ApiImageUtils.MakeBitmapImage(Texture.GetTextureFromHash(new(0x80C0D9B8)), 120, 120);
        about.Show();
    }

    public class Gear_ItemEntry : CharmUIElement
    {
        public APIPlugItem GearItem { get; set; }

        private readonly APIPlugItem _defaultShader;
        private APIPlugItem _overrideShader;
        private bool _checked = false;

        public APIPlugItem OverrideShader
        {
            get
            {
                Check();
                return _overrideShader;
            }
            set
            {
                Check();
                if (!CanOverrideShader || _overrideShader == value)
                    return;

                _overrideShader = value ?? _defaultShader;
                OnPropertyChanged(nameof(OverrideShader));
            }
        }

        public bool CanOverrideShader
        {
            get
            {
                Check();
                return _overrideShader is not null;
            }
        }

        public InventoryItem? ExportShader =>
            OverrideShader != null && OverrideShader.Item.ApiHash != _defaultShader.Item.ApiHash ? OverrideShader.Item : null;

        public void ResetOverrideShader() => OverrideShader = _defaultShader;

        private void Check()
        {
            if (_checked)
                return;

            _checked = true;
            if (_defaultShader is not null && IsPlayerGear(Item))
                _overrideShader = _defaultShader;
        }

        private static bool IsPlayerGear(InventoryItem item)
        {
            if (item.IsShader || item.IsEmote || item.IsFinisher || item.Type is "Artifact" or "Seasonal Artifact")
                return false;

            return item.TagData.Unk90.GetValue(item.GetReader()) is S80807377 block
                && (block.DefaultDyes.Any() || block.LockedDyes.Any());
        }

        public InventoryItem Item => GearItem.Item;
        public Gear_ItemEntry(InventoryItem item, APIPlugItem defaultShader)
        {
            GearItem = new APIPlugItem(item);
            _defaultShader = defaultShader;
        }
    }

    public class Dare_ItemCategory : CharmUIElement
    {
        private string _categoryName;
        public string CategoryName
        {
            get => _categoryName;
            set
            {
                if (_categoryName != value)
                {
                    _categoryName = value;
                    OnPropertyChanged(nameof(CategoryName));
                }
            }
        }

        private int _categoryAmount;
        public int CategoryAmount
        {
            get => _categoryAmount;
            set
            {
                if (_categoryAmount != value)
                {
                    _categoryAmount = value;
                    OnPropertyChanged(nameof(CategoryAmount));
                }
            }
        }

        private DestinyTraitID _categoryType;
        public DestinyTraitID CategoryType
        {
            get => _categoryType;
            set
            {
                if (_categoryType != value)
                {
                    _categoryType = value;
                    OnPropertyChanged(nameof(CategoryType));
                }
            }
        }

        private ObservableCollection<Gear_ItemEntry> _items = new();
        public ObservableCollection<Gear_ItemEntry> Items
        {
            get => _items;
            set
            {
                if (_items != value)
                {
                    _items = value;
                    OnPropertyChanged(nameof(Items));
                }
            }
        }

        private int _itemsPerPage = 24;
        public int ItemsPerPage
        {
            get => _itemsPerPage;
            set
            {
                if (_itemsPerPage != value)
                {
                    _itemsPerPage = value;
                    OnPropertyChanged(nameof(ItemsPerPage));
                }
            }
        }
    }


}
