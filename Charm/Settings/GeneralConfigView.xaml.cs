using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using Arithmic;
using Charm.Shared;
using Tiger;
using Tiger.Exporters;
using ComboBox = System.Windows.Controls.ComboBox;
using MessageBox = System.Windows.MessageBox;
using UserControl = System.Windows.Controls.UserControl;

namespace Charm;

public partial class GeneralConfigView : UserControl
{
    public GeneralConfigView()
    {
        InitializeComponent();
        _config = TigerInstance.GetSubsystem<ConfigSubsystem>();
    }

    public void OnControlLoaded(object sender, RoutedEventArgs e)
    {
        PopulateConfigPanel();
    }

    private ComboBox _packagePathStrategyComboBox;
    private ConfigSubsystem _config;
    private static TigerStrategy _packagePathStrategy = TigerStrategy.NONE;

    private void PopulateConfigPanel()
    {
        bool bVal;

        #region General
        // ---- General settings panel ----
        GeneralConfigPanel.Children.Clear();

        // Strategy
        ConfigSettingComboControl cs = new();
        cs.SettingName = "Game Version";
        TigerStrategy csval = _config.GetCurrentStrategy();
        cs.SettingsCombobox.ItemsSource = MakeEnumComboBoxItems<TigerStrategy>(); //MakeEnumComboBoxItems((TigerStrategy val) => Strategy.HasConfiguration(val));
        cs.SettingsCombobox.SelectedIndex = cs.SettingsCombobox.ItemsSource.Cast<ComboBoxItem>().ToList().FindIndex(x => (TigerStrategy)x.Tag == csval);
        if (cs.SettingsCombobox.SelectedIndex == -1)
        {
            cs.SettingsCombobox.SelectedIndex = 0;
        }
        cs.SettingsCombobox.SelectionChanged += CurrentStrategy_OnSelectionChanged;

        cs.ChangeButton.Visibility = Visibility.Hidden;
        GeneralConfigPanel.Children.Add(cs);

        // Packages path
        if (_packagePathStrategy == TigerStrategy.NONE)
        {
            _packagePathStrategy = _config.GetCurrentStrategy();
        }

        ConfigSettingControl cpp = new();
        // cpp.Settings.Children.Add(_packagePathStrategyComboBox);
        cpp.SettingName = "Packages Path";
        if (_packagePathStrategy == TigerStrategy.NONE)
        {
            cpp.SettingValue = "Cannot set packages path without a version selected";
            cpp.ChangeButton.IsEnabled = false;
        }
        else
        {
            string packagesPath = _config.GetPackagesPath(_packagePathStrategy);
            cpp.SettingValue = packagesPath == "" ? "Not Set (Required)" : packagesPath;
            cpp.ChangeButton.Click += PackagesPath_OnClick;
        }
        GeneralConfigPanel.Children.Add(cpp);


        // Save path
        ConfigSettingControl csp = new();
        csp.SettingName = "Export Save Path";
        string exportSavePath = _config.GetExportSavePath();
        csp.SettingValue = exportSavePath == "" ? "Not Set (Required)" : exportSavePath;
        csp.ChangeButton.Click += ExportSavePath_OnClick;
        GeneralConfigPanel.Children.Add(csp);
        #endregion


        #region Exporting
        // ---- Exporting settings panel ----
        ExportingConfigPanel.Children.Clear();

        // Output texture format
        ConfigSettingComboControl ctf = new()
        {
            SettingName = "Output Texture Format",
            SettingLabel = "(Use PNG or TGA in Blender)"
        };
        TextureExportFormat etfval = _config.GetOutputTextureFormat();
        ctf.SettingsCombobox.ItemsSource = MakeEnumComboBoxItems<TextureExportFormat>();
        ctf.SettingsCombobox.SelectedIndex = (int)etfval;
        ctf.SettingsCombobox.SelectionChanged += OutputTextureFormat_OnSelectionChanged;
        ctf.ChangeButton.Visibility = Visibility.Hidden;
        ExportingConfigPanel.Children.Add(ctf);

        // Whether to export shader hlsl files
        ConfigSettingToggleControl hlsl = new()
        {
            SettingName = "Export Shader HLSL",
            SettingLabel = "Save shader hlsl code, can slow down larger exports such as maps."
        };
        bVal = _config.GetSaveShaderHLSL();
        hlsl.SettingValue = bVal.ToString();
        hlsl.ChangeButton.Click += SaveShaderHLSL_OnClick;
        ExportingConfigPanel.Children.Add(hlsl);

        // Whether to export cubemaps as equirectangular projected
        ConfigSettingToggleControl equirectCubemaps = new()
        {
            SettingName = "Export Equirectangular Cubemaps",
            SettingLabel = "Export cubemaps as spherical (equirectangular), alongside the default cross layout."
        };
        bVal = _config.GetExportEquirectCubemaps();
        equirectCubemaps.SettingValue = bVal.ToString();
        equirectCubemaps.ChangeButton.Click += ExportEquirectCubemaps_OnClick;
        ExportingConfigPanel.Children.Add(equirectCubemaps);


        // Store all exported map assets in a single "Maps/Assets/" folder
        // instead of "ExportPath/(MapName)/".
        ConfigSettingToggleControl cfe = new()
        {
            SettingName = "Unified Map Asset Exports",
            SettingLabel = "Export all map assets to a single \"Maps/Assets/\" folder."
        };
        bVal = _config.GetSingleFolderMapAssetsSetting();
        cfe.SettingValue = bVal.ToString();
        cfe.ChangeButton.Click += SingleFolderMapAssetsEnabled_OnClick;
        ExportingConfigPanel.Children.Add(cfe);

        // One FBX per static map instead of one per static mesh, imports into Blender much faster
        ConfigSettingToggleControl combinedFbx = new()
        {
            SettingName = "Combined Static Map FBX",
            SettingLabel = "Export each static map as a single FBX instead of one per static mesh.\n- Overrides \"Unified Map Asset Exports\" while enabled."
        };
        bVal = _config.GetCombinedStaticMapFbxEnabled();
        combinedFbx.SettingValue = bVal.ToString();
        combinedFbx.ChangeButton.Click += CombinedStaticMapFbxEnabled_OnClick;
        ExportingConfigPanel.Children.Add(combinedFbx);
        #endregion

        #region Animation
        // ---- Animation exporting settings panel ----
        AnimationConfigPanel.Children.Clear();

        // Whether to export animations with entities
        ConfigSettingToggleControl expAnim = new()
        {
            SettingName = "Export Animations",
            SettingLabel = "Export animations with entities.\n- Can slow down export times on entities with many animations."
        };
        expAnim.SettingValue = _config.GetExportAnimations().ToString();
        expAnim.ChangeButton.Click += ExportAnimations_OnClick;
        AnimationConfigPanel.Children.Add(expAnim);

        ConfigSettingToggleControl deltaAnims = new()
        {
            SettingName = "Export Additive Animations As Deltas",
            SettingLabel = "Export additive animations as deltas so they can easily be added onto other animations (NLA/additive layers)."
        };
        deltaAnims.SettingValue = _config.GetExportAdditiveAsDelta().ToString();
        deltaAnims.ChangeButton.Click += ExportAdditiveAsDelta_OnClick;
        AnimationConfigPanel.Children.Add(deltaAnims);

        ConfigSettingToggleControl individualAnims = new()
        {
            SettingName = "Export Individual Animations",
            SettingLabel = "Export each animation as its own FBX to an Animations folder next to the model.\n" +
                           "- WARNING: When disabled, animations are written into the model's FBX. Entities with hundreds of animations can then take many minutes to export, the time grows exponentially with the number of animations."
        };
        individualAnims.SettingValue = _config.GetExportIndividualAnimations().ToString();
        individualAnims.ChangeButton.Click += ExportIndividualAnimations_OnClick;
        AnimationConfigPanel.Children.Add(individualAnims);
        #endregion

        #region Rendering
        // ---- Rendering settings panel ----
        RenderingConfigPanel.Children.Clear();

        if (IRenderer.CharmRenderer is not null)
        {
            ConfigSettingToggleControl cusRend = new()
            {
                SettingName = "Custom Renderer",
                SettingLabel = "Enables a custom renderer for models.\n- Full rendering on Latest, basic on older versions."
            };
            bVal = _config.GetCustomRenderer();
            cusRend.SettingValue = bVal.ToString();
            cusRend.ChangeButton.Click += CustomRenderer_OnClick;
            cusRend.IsEnabled = true;

            RenderingConfigPanel.Children.Add(cusRend);
        }
        #endregion

        #region Misc
        // ---- Misc settings panel ----
        MiscConfigPanel.Children.Clear();

        ConfigSettingToggleControl disBg = new()
        {
            SettingName = "Animated Background",
            SettingLabel = "Requires a restart to take effect."
        };
        bVal = _config.GetAnimatedBackground();
        disBg.SettingValue = bVal.ToString();
        disBg.ChangeButton.Click += AnimatedBackground_OnClick;
        MiscConfigPanel.Children.Add(disBg);

        ConfigSettingToggleControl disME = new()
        {
            SettingName = "Motion Effects",
            SettingLabel = "Enables a fake parallax effect when moving the mouse in menus."
        };
        bVal = _config.GetMotionEffects();
        disME.SettingValue = bVal.ToString();
        disME.ChangeButton.Click += MotionEffects_OnClick;
        MiscConfigPanel.Children.Add(disME);

        ConfigSettingToggleControl disHL = new()
        {
            SettingName = "Holofoil Effect",
            SettingLabel = "Enables the Holofoil effect on weapon icons in the API View"
        };
        bVal = _config.GetHolofoilShader();
        disHL.SettingValue = bVal.ToString();
        disHL.ChangeButton.Click += HolofoilShader_OnClick;
        MiscConfigPanel.Children.Add(disHL);

        #endregion
    }

    private List<ComboBoxItem> MakeEnumComboBoxItems<T>() where T : Enum
    {
        return MakeEnumComboBoxItems<T>((T val) => true);
    }

    private List<ComboBoxItem> MakeEnumComboBoxItems<T>(Func<T, bool> filterAction) where T : Enum
    {
        List<ComboBoxItem> items = new();
        foreach (T val in Enum.GetValues(typeof(T)))
        {
            if (filterAction(val))
            {
                items.Add(new ComboBoxItem { Content = EnumExtensions.GetEnumDescription(val).ToUpper(), Tag = val });
            }
        }
        return items;
    }

    private void PackagesPath_OnClick(object sender, RoutedEventArgs e)
    {
        //TigerStrategy strategy = (TigerStrategy)(_packagePathStrategyComboBox.SelectedItem as ComboBoxItem).Tag;
        OpenPackagesPathDialog(_packagePathStrategy);
        PopulateConfigPanel();
    }

    private bool OpenPackagesPathDialog(TigerStrategy strategy)
    {
        using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
        {
            // todo customise this per strategy?
            dialog.Description = "Select the folder where your packages for the relevant version (*.pkg) are located";
            bool success = false;
            System.Windows.Forms.DialogResult result = dialog.ShowDialog();
            if (result == System.Windows.Forms.DialogResult.OK)
            {
                success = _config.TrySetPackagePath(dialog.SelectedPath, strategy);
            }
            else
            {
                return false;
            }

            if (!success)
            {
                MessageBox.Show("Directory selected is invalid, please select the correct packages directory.");
                return false;
            }
            else
            {
                return Strategy.AddNewStrategy(strategy, _config.GetPackagesPath(strategy));
            }
        }
    }

    private void ExportSavePath_OnClick(object sender, RoutedEventArgs e)
    {
        OpenExportSavePathDialog();
        PopulateConfigPanel();
        if (ConsiderShowingMainMenu())
        {
            var _mainWindow = Window.GetWindow(this) as MainWindow;
            _mainWindow.SetCurrentTab("MAIN MENU");
        }

    }

    private bool ConsiderShowingMainMenu()
    {
        if (_config.GetPackagesPath(Strategy.CurrentStrategy) != "" && _config.GetExportSavePath() != "")
        {
            var _mainWindow = Window.GetWindow(this) as MainWindow;
            if (_mainWindow.MainMenuTab.Visibility == Visibility.Visible) // already showing
                return false;

            _mainWindow.ShowMainMenu();
            return true;
        }
        return false;
    }

    private void OpenExportSavePathDialog()
    {
        using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
        {
            dialog.Description = "Select the folder to export to";
            bool success = false;
            while (!success)
            {
                DialogResult result = dialog.ShowDialog();
                if (result is DialogResult.OK)
                {
                    string exeDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                    if (dialog.SelectedPath.Contains(exeDirectory + "\\") || dialog.SelectedPath == exeDirectory)
                    {
                        MessageBox.Show("You cannot export to the same directory as the executable.");
                        continue;
                    }
                    if (dialog.SelectedPath.Contains("."))
                    {
                        MessageBox.Show("Export path can not contain a period, this currently breaks texture exporting.");
                        continue;
                    }

                    success = _config.TrySetExportSavePath(dialog.SelectedPath);
                }
                else if (result is DialogResult.Cancel or DialogResult.Abort)
                {
                    return;
                }

                if (!success)
                {
                    MessageBox.Show("Directory selected is invalid, please select the correct directory.");
                }
            }
        }
    }

    private void SingleFolderMapAssetsEnabled_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetSingleFolderMapAssetsEnabled(!_config.GetSingleFolderMapAssetsSetting());
        PopulateConfigPanel();
    }

    private void CombinedStaticMapFbxEnabled_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetCombinedStaticMapFbxEnabled(!_config.GetCombinedStaticMapFbxEnabled());
        PopulateConfigPanel();
    }

    private void OutputTextureFormat_OnSelectionChanged(object sender, RoutedEventArgs e)
    {
        int index = ((sender as ComboBox).DataContext as ConfigSettingComboControl).SettingsCombobox.SelectedIndex;
        _config.SetOutputTextureFormat((TextureExportFormat)index);
        TextureExporter.SetTextureFormat(_config.GetOutputTextureFormat());
        PopulateConfigPanel();
    }

    // This is a mess
    private async void CurrentStrategy_OnSelectionChanged(object sender, RoutedEventArgs e)
    {
        var prevStrat = Strategy.CurrentStrategy;
        TigerStrategy targetStrategy = (TigerStrategy)(((sender as ComboBox).DataContext as ConfigSettingComboControl).SettingsCombobox.SelectedItem as ComboBoxItem).Tag;

        MainWindow.Progress.SetProgressStage(
            $"Changing from {prevStrat.GetEnumDescription()} to {targetStrategy.GetEnumDescription()}");

        // dumb but allows with progress view to show up without wrapping shit in a task.run, which causes more headaches
        await Task.Delay(100);

        bool hasConfig = Strategy.HasConfiguration(targetStrategy);
        if (!hasConfig)
        {
            Log.Warning($"Strategy {targetStrategy} has no configuration set.");
            Strategy.SetStrategy(TigerStrategy.NONE);

            bool result = OpenPackagesPathDialog(targetStrategy);
            if (!result)
            {
                MainWindow.Progress.CompleteStage();
                SetStrategy(prevStrat);
                return;
            }
        }

        MainWindow.Progress.CompleteStage();
        SetStrategy(targetStrategy);
        ConsiderShowingMainMenu();
    }

    private void SetStrategy(TigerStrategy targetStrategy)
    {
        _packagePathStrategy = targetStrategy;
        _config.SetCurrentStrategy(targetStrategy);
        Strategy.SetStrategy(targetStrategy);

        PopulateConfigPanel();
    }

    private void AnimatedBackground_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetAnimatedBackground(!_config.GetAnimatedBackground());
        PopulateConfigPanel();
    }

    private void MotionEffects_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetMotionEffects(!_config.GetMotionEffects());
        PopulateConfigPanel();
    }

    private void HolofoilShader_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetHolofoilShader(!_config.GetHolofoilShader());
        PopulateConfigPanel();
    }

    private void CustomRenderer_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetCustomRenderer(!_config.GetCustomRenderer());
        if (!_config.GetCustomRenderer())
            CustomWarning("It's recommended to keep this enabled for the best experience.\nIf you're having issues with it, please report! (A restart is recommended)");

        PopulateConfigPanel();
    }

    private void ExportAdditiveAsDelta_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetExportAdditiveAsDelta(!_config.GetExportAdditiveAsDelta());
        PopulateConfigPanel();
    }

    private void ExportIndividualAnimations_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetExportIndividualAnimations(!_config.GetExportIndividualAnimations());
        if (!_config.GetExportIndividualAnimations())
            CustomWarning("It's recommended to keep this enabled!");

        PopulateConfigPanel();
    }

    private void ExportAnimations_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetExportAnimations(!_config.GetExportAnimations());
        //ExperimentalWarning(_config.GetExportAnimations());

        PopulateConfigPanel();
    }

    private void SaveShaderHLSL_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetSaveShaderHLSL(!_config.GetSaveShaderHLSL());
        PopulateConfigPanel();
    }

    private void ExportEquirectCubemaps_OnClick(object sender, RoutedEventArgs e)
    {
        _config.SetExportEquirectCubemaps(!_config.GetExportEquirectCubemaps());
        PopulateConfigPanel();
    }

    private void ExperimentalWarning(bool enabled)
    {
        string title = !enabled ? "EXPERIMENTAL FEATURE DISABLED!" : "EXPERIMENTAL FEATURE ENABLED!";
        string desc = !enabled ? "A restart is recommended." : "Things may get a little quirky. Please report any issues you may run into.";
        NotificationBanner warn = new()
        {
            Icon = "⚠️",
            Title = title,
            Description = desc,
            Style = NotificationBanner.PopupStyle.Warning
        };
        warn.Show();
    }

    private void CustomWarning(string message)
    {
        NotificationBanner warn = new()
        {
            Icon = "⚠️",
            Title = "WARNING!",
            Description = message,
            Style = NotificationBanner.PopupStyle.Warning
        };
        warn.Show();
    }
}

public class ConfigViewSectionData
{
    public string Icon { get; set; }
    public string Title { get; set; }
}
