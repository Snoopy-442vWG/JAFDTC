// ********************************************************************************************************************
//
// ConfigurationListPage.xaml.cs -- ui c# for configuration list page that provides the top-level ui
//
// Copyright(C) 2023-2025 ilominar/raven
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General
// Public License as published by the Free Software Foundation, either version 3 of the License, or (at your
// option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the
// implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU General Public License
// for more details.
//
// You should have received a copy of the GNU General Public License along with this program.  If not, see
// <https://www.gnu.org/licenses/>.
//
// ********************************************************************************************************************

using JAFDTC.Models;
using JAFDTC.Models.Core;
using JAFDTC.UI.Base;
using JAFDTC.Utilities;
using JAFDTC.Utilities.Networking;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;

namespace JAFDTC.UI.App
{
    /// <summary>
    /// top level page in ui: list of configurations along with controls to add/delete/etc.
    /// </summary>
    public sealed partial class ConfigurationListPage : Page
    {
        // ------------------------------------------------------------------------------------------------------------
        //
        // windoze interfaces & data structs
        //
        // ------------------------------------------------------------------------------------------------------------

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        // ------------------------------------------------------------------------------------------------------------
        //
        // properties
        //
        // ------------------------------------------------------------------------------------------------------------

        // the AutoSuggestBox used for configuration filtering is elsewhere in the visual tree. we, at some point,
        // will get a reference to that control and hook interesting events here.

        private AutoSuggestBox _configFilterBox;
        public AutoSuggestBox ConfigFilterBox
        {
            get => _configFilterBox;
            set
            {
                if (_configFilterBox != value)
                {
                    if (_configFilterBox != null)
                    {
                        _configFilterBox.TextChanged -= ConfigFilterBox_TextChanged;
                        _configFilterBox.QuerySubmitted -= ConfigFilterBox_QuerySubmitted;
                        _configFilterBox.SuggestionChosen -= ConfigFilterBox_SuggestionChosen;
                    }
                    _configFilterBox = value;
                    if (_configFilterBox != null)
                    {
                        _configFilterBox.TextChanged += ConfigFilterBox_TextChanged;
                        _configFilterBox.QuerySubmitted += ConfigFilterBox_QuerySubmitted;
                        _configFilterBox.SuggestionChosen += ConfigFilterBox_SuggestionChosen;
                    }
                }
            }
        }

        private JAFDTC.App CurApp { get; set; }

        private ConfigurationList ConfigList { get; set; }

        private AirframeTypes CurAirframe { get; set; }

        private IConfiguration CurConfigEditing { get; set; }

        private bool IsRebuildPending { get; set; }

        private bool IsNavPending { get; set; }

        private bool IsClipboardValid { get; set; }

        // ------------------------------------------------------------------------------------------------------------
        //
        // construction
        //
        // ------------------------------------------------------------------------------------------------------------

        public ConfigurationListPage()
        {
            CurApp = Application.Current as JAFDTC.App;
            CurApp.PropertyChanged += AppPropertyChangedHandler;

            Clipboard.ContentChanged += ClipboardChangedHandler;

            InitializeComponent();

            CurConfigEditing = null;
            IsRebuildPending = false;
            IsNavPending = false;

            if (Settings.LastAirframeSelection >= uiBarComboAirframe.Items.Count)
                Settings.LastAirframeSelection = 0;

            TextBlock item = (TextBlock)uiBarComboAirframe.Items[Settings.LastAirframeSelection];
            CurAirframe = (AirframeTypes)int.Parse((string)item.Tag);

            // F-16C is soft-hidden for 1.6.0; if a saved selection resolves to it, fall back to the A-10C.
            if (CurAirframe == AirframeTypes.F16C)
            {
                Settings.LastAirframeSelection = 0;
                item = (TextBlock)uiBarComboAirframe.Items[0];
                CurAirframe = (AirframeTypes)int.Parse((string)item.Tag);
            }

            ConfigList = new ConfigurationList(CurAirframe);

            if (!string.IsNullOrEmpty(Settings.LastConfigFilenameSelection))
            {
                int iMatch = -1;
                for (int i = 0; i < ConfigList.ConfigsFiltered.Count; i++)
                    if (ConfigList.ConfigsFiltered[i].Filename == Settings.LastConfigFilenameSelection)
                        iMatch = i;
                if (iMatch == -1)
                {
                    Settings.LastConfigFilenameSelection = "";
                }
                else
                {
                    uiCfgListView.SelectedIndex = iMatch;
                    DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                    {
                        object selectedItem = uiCfgListView.SelectedItem;
                        if (selectedItem != null)
                            uiCfgListView.ScrollIntoView(selectedItem);
                    });
                }
            }

            uiBarComboAirframe.SelectedIndex = Settings.LastAirframeSelection;
            UpdateAirframeIcon(CurAirframe);

            // this will rebuild interface state...
            //
            ClipboardChangedHandler(null, null);
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // file activations
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// handle file activations for one or more .jafdtc files (encoded IConfiguration instances) by inserting the
        /// activiated file(s) into the configuration database, updating the currently-selected configuration in the
        /// configuration list, and interacting with the user as necessary/requested. returns true on success, null
        /// on error or cancellation (method will alert users if the ui is enabled and there was an error).
        /// </summary>
        public async Task<bool?> ImportFile(XamlRoot root, string path)
        {
            try
            {
                FileManager.Log($"ConfigurationListPage:ImportFiles {path}");
                IConfiguration curConfig = await ExchangeConfigUIHelper.ImportFile(root, ConfigList, path);
                if (curConfig != null)
                {
                    uiCfgListView.SelectedItem = curConfig;
                    return true;
                }
            }
            catch (Exception ex)
            {
                FileManager.Log($"ConfigurationListPage:ImportFiles exception {ex}");
                if (root != null)
                    await Utilities.Message1BDialog(root, "Import Failed", "Unable to import into a new configuration.");
            }
            return null;
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // configuration operations
        //
        // ------------------------------------------------------------------------------------------------------------

        public delegate bool ConfigOpHandler(string name, object arg = null);

        /// <summary>
        /// ConfigOpHandler to add a new configuration for the selected airframe with the given name. the name is
        /// assumed to be legal (e.g., not a duplicate, non-zero length, etc.).
        /// 
        /// </summary>
        private bool AddConfigNameOpHandler(string name, object arg = null)
        {
            return (ConfigList.Create(CurAirframe, name) != null);
        }

        /// <summary>
        /// ConfigOpHandler to rename the selected configuration to the given name. the name is assumed to be legal
        /// (e.g., not a duplicate, non-zero length, etc.).
        /// </summary>
        private bool RenameConfigNameOpHandler(string name, object arg = null)
        {
            ConfigList.Rename((IConfiguration)uiCfgListView.SelectedItem, name);
            return true;
        }

        /// <summary>
        /// ConfigOpHandler to create a new configuration that is a copy of the selected configuration with the given
        /// name. the name is assumed to be legal (e.g., not a duplicate, non-zero length, etc.).
        /// </summary>
        private bool CopyConfigNameOpHandler(string name, object arg = null)
        {
            ConfigList.Copy((IConfiguration)uiCfgListView.SelectedItem, name);
            return true;
        }

        /// <summary>
        /// check to make sure a configuration name is valid. valid names should be unique across all existing
        /// configurations for the airframe and should not be zero length. returns null if valid, a non-null error
        // message if not.
        /// </summary>
        private string ValidateConfigName(string name)
        {
            string message = null;
            if (string.IsNullOrEmpty(name))
                return "The name may not be empty.";
            else if (ConfigList.IsNameUnique(name) == false)
                message = "There is already a configuration with that name.";
            return message;
        }

        /// <summary>
        /// prompt for a configuration name, validate it, and perform an operation on the configuration list (e.g.,
        /// update an existing configuration, add a new configuration, etc.). the operation uses the validated
        /// name and is provided by the ConfigOpHandler callback.
        /// </summary>
        private async void PromptForConfigName(string title, string prompt, string initialName,
                                               ConfigOpHandler handler, object cfgHandlerArg = null)
        {
            GetNameDialog nameDialog = new(initialName, prompt)
            {
                XamlRoot = Content.XamlRoot,
                Title = title
            };
            ContentDialog errDialog = new()
            {
                XamlRoot = Content.XamlRoot,
                Title = "Invalid Name",
                PrimaryButtonText = "OK",
            };
            string message;

            ContentDialogResult result;
            while (true)
            {
                result = await nameDialog.ShowAsync();
                if ((result == ContentDialogResult.None) ||
                    ((message = ValidateConfigName(nameDialog.Value)) == null))
                {
                    break;
                }
                errDialog.Content = message;
                await errDialog.ShowAsync();
            }
            if (result == ContentDialogResult.Primary)
            {
                if (!handler(nameDialog.Value, cfgHandlerArg))
                    await Utilities.Message1BDialog(Content.XamlRoot, "Something Went Wrong?", "That operation failed, bruh. Bummer.");
                RebuildInterfaceState();
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // ui utility
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// advance the selected configuration to the next one in the list. play an audio beep if we're already at
        /// the end of the list.
        /// </summary>
        public void NextConfiguration(bool isFirst)
        {
            if ((uiCfgListView.SelectedIndex == -1) && (ConfigList.ConfigsFiltered.Count > 0))
                uiCfgListView.SelectedIndex = 0;
            if ((uiCfgListView.SelectedIndex == -1) ||
                (!isFirst && (uiCfgListView.SelectedIndex == (ConfigList.ConfigsFiltered.Count - 1))))
            {
                General.PlayAudio("ux_error.wav");
            }
            else
            {
                if (!isFirst)
                    uiCfgListView.SelectedIndex += 1;
                string name = ((IConfiguration)uiCfgListView.SelectedItem).Name;
                StatusMessageTx.Send(name);

                Settings.LastConfigFilenameSelection = name;
            }
        }

        /// <summary>
        /// advance the selected configuration to the previous one in the list. play an audio beep if we're already
        /// at the beginning of the list.
        /// </summary>
        public void PreviousConfiguration(bool isFirst)
        {
            if ((uiCfgListView.SelectedIndex == -1) && (ConfigList.ConfigsFiltered.Count > 0))
                uiCfgListView.SelectedIndex = 0;
            if ((uiCfgListView.SelectedIndex == -1) ||(!isFirst && (uiCfgListView.SelectedIndex == 0)))
            {
                General.PlayAudio("ux_error.wav");
            }
            else
            {
                if (!isFirst)
                    uiCfgListView.SelectedIndex -= 1;
                string name = ((IConfiguration)uiCfgListView.SelectedItem).Name;
                StatusMessageTx.Send(name);

                Settings.LastConfigFilenameSelection = name;
            }
        }

        /// <summary>
        /// navigate to editor page for configuration currently selected in the configuration list view.
        /// </summary>
        private void OpenConfigurationEditor()
        {
            if (!IsNavPending && (uiCfgListView.SelectedItem is IConfiguration config))
            {
                config.CleanupSystemLinks([.. ConfigList.UIDtoConfigMap.Keys ]);

                IsNavPending = true;
                CurConfigEditing = config;
                MainWindow mainWindow = (MainWindow)(Application.Current as JAFDTC.App)?.Window;
                mainWindow.SetConfigFilterBoxVisibility(Visibility.Collapsed);
                ConfigEditorPageNavArgs navArgs = new(null, config, null, ConfigList.UIDtoConfigMap, null);
                Frame.Navigate(typeof(ConfigurationPage), navArgs, new DrillInNavigationTransitionInfo());
            }
        }

        /// <summary>
        /// core dcs status ok/error icon setup.
        /// </summary>
        private void DCSStatusIconSetup(FontIcon icon, bool isOK)
        {
            icon.Glyph = (isOK) ? "\xE73E" : "\xE894";
            icon.Foreground = (SolidColorBrush)((isOK) ? Resources["StatusOKBrush"] : Resources["StatusErrorBrush"]);
        }

        /// <summary>
        /// rebuild user interface state sucha as theenable state of the command bars.
        /// </summary>
        public void RebuildInterfaceState()
        {
            if (!IsRebuildPending)
            {
                IsRebuildPending = true;
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    DCSStatusIconSetup(uiStatsIconLua, DCSLuaManager.IsLuaInstalled());
                    DCSStatusIconSetup(uiStatsIconLaunch, CurApp.IsDCSRunning);
                    DCSStatusIconSetup(uiStatsIconExport,
                                       CurApp.IsDCSAvailable && (CurAirframe == CurApp.DCSActiveAirframe));

                    uiStatsAirframe.Text = Globals.AirframeShortNames[CurApp.DCSActiveAirframe];

                    string sep = (!string.IsNullOrEmpty(Settings.WingName) &&
                                  !string.IsNullOrEmpty(Settings.Callsign)) ? " | " : "";
                    if (!string.IsNullOrEmpty(Settings.WingName) || !string.IsNullOrEmpty(Settings.Callsign))
                        uiStatsValuePilot.Text = $"{Settings.WingName}{sep}“{Settings.Callsign}”";
                    else
                        uiStatsValuePilot.Text = "Set Your Callsign Through Settings";

                    IConfiguration config = (IConfiguration)uiCfgListView.SelectedItem;
                    bool isEnabled = (config != null);
                    bool isJetMatched = (config != null) && (CurApp.DCSActiveAirframe == config.Airframe);
                    uiBarBtnEdit.IsEnabled = isEnabled;
                    uiBarBtnCopy.IsEnabled = isEnabled;
                    uiBarBtnDelete.IsEnabled = isEnabled;
                    uiBarBtnRename.IsEnabled = isEnabled;
                    uiBarBtnExport.IsEnabled = isEnabled;
                    uiBarBtnLoadJet.IsEnabled = (isEnabled && CurApp.IsDCSAvailable && isJetMatched && 
                                                 !CurApp.IsDCSUploadInFlight);
                    if (uiBarBtnLoadJet.IsEnabled)
                        uiBarBtnLoadJet.Foreground = (SolidColorBrush)Resources["LoadJetFgEnabled"];
                    else
                        uiBarBtnLoadJet.ClearValue(Microsoft.UI.Xaml.Controls.Control.ForegroundProperty);
                    uiBarBtnLoadJetIcon.Glyph = (CurApp.IsDCSUploadInFlight) ? "\xEB4C" : "\xE709";
                    uiBarBtnFocusDCS.IsEnabled = CurApp.IsDCSAvailable;
                    IsRebuildPending = false;
                });
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // ui interactions
        //
        // ------------------------------------------------------------------------------------------------------------

        // ---- configuration filter search box -----------------------------------------------------------------------

        // NOTE: this widget is not part of our layout for... reasons... we'll get a reference to it from someone
        // NOTE: else and manage it here.

        /// <summary>
        /// text changed in filter box: update the list of "suitable" items to present to the uer.
        /// </summary>
        private void ConfigFilterBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                List<string> suitableItems = ConfigList.FilterHits(sender.Text);
                if (suitableItems.Count == 0)
                    suitableItems.Add("No Matching Configurations Found");
                sender.ItemsSource = suitableItems;
            }
        }

        /// <summary>
        /// query submitted in filter box: filters the list of configurations by the submitted query.
        /// </summary>
        private void ConfigFilterBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            ConfigList.FilterConfigs(sender.Text);
        }

        /// <summary>
        /// query suggestion chosen from filter box: if the user selects the "no matching" sentinel, map the suggestion
        /// back onto "no filter".
        /// </summary>
        private void ConfigFilterBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            if (args.SelectedItem.Equals("No Matching Configurations Found"))
                ConfigFilterBox.Text = "";
        }

        // ---- airframe selection ------------------------------------------------------------------------------------

        /// <summary>
        /// airframe selection changed: if we're on a different airframe, use the config list model to reload with the
        /// configurations for the newly-selected airframe.
        /// </summary>
        private void BarComboAirframe_SelectionChanged(object sender, RoutedEventArgs args)
        {
            TextBlock item = (TextBlock)uiBarComboAirframe.SelectedItem;
            AirframeTypes newAirframe = (item != null) ? (AirframeTypes)int.Parse((string)item.Tag) : CurAirframe;
            UpdateAirframeIcon(newAirframe);
            if (newAirframe != CurAirframe)
            {
                ConfigFilterBox.Text = "";
                ConfigList.FilterConfigs(ConfigFilterBox.Text);
                CurAirframe = newAirframe;
                ConfigList.LoadConfigurationsForAirframe(CurAirframe);
                Settings.LastAirframeSelection = uiBarComboAirframe.SelectedIndex;
                RebuildInterfaceState();
            }
        }

        /// <summary>
        /// update the airframe silhouette shown at the left of the toolbar to match the airframe.
        /// </summary>
        private void UpdateAirframeIcon(AirframeTypes airframe)
        {
            if (uiAirframeIcon == null)
                return;
            string asset = airframe switch
            {
                AirframeTypes.A10C => "af_a10c.png",
                AirframeTypes.AH64D => "af_ah64d.png",
                AirframeTypes.C130J => "af_c130j.png",
                AirframeTypes.CH47F => "af_ch47f.png",
                AirframeTypes.F15E => "af_f15e.png",
                AirframeTypes.FA18C => "af_f18c.png",
                _ => null
            };
            if (asset != null)
            {
                uiAirframeIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(
                    new Uri($"ms-appx:///Assets/{asset}"));
                uiAirframeIcon.Visibility = Visibility.Visible;
            }
            else
            {
                uiAirframeIcon.Visibility = Visibility.Collapsed;
            }
        }

        // ---- command bar / commands --------------------------------------------------------------------------------

        /// <summary>
        /// open command: open the selected configuration for editing.
        /// </summary>
        private void CmdOpen_Click(object sender, RoutedEventArgs args)
        {
            OpenConfigurationEditor();
        }

        /// <summary>
        /// add command: prompt for a name and create a new configuration with that name.
        /// </summary>
        private void CmdAdd_Click(object sender, RoutedEventArgs args)
        {
            PromptForConfigName("Create New Configuration", "Enter a name for the new configuration:", null,
                                AddConfigNameOpHandler);
        }

        /// <summary>
        /// copy command: prompt for a name for a copy of the selected configuration and create a copy with the
        /// specified name.
        /// </summary>
        private void CmdCopy_Click(object sender, RoutedEventArgs args)
        {
            if (uiCfgListView.SelectedItem is IConfiguration config)
                PromptForConfigName("Duplicate Configuration", "Enter a name for the duplicated configuration:",
                                    $"{config.Name} Copy", CopyConfigNameOpHandler);
        }

        /// <summary>
        /// paste command: check if we have a valid clipbaoard and, if so, paste it into the selected configuration.
        /// the only ui updates are at list level; these are handled by a ConfigurationSavedHandler.
        /// </summary>
        private async void CmdPaste_Click(object sender, RoutedEventArgs args)
        {
            if (IsClipboardValid && uiCfgListView.SelectedItem is IConfiguration config)
            {
                ClipboardData cboard = await General.ClipboardDataAsync();
                if (config.Deserialize(cboard?.SystemTag, cboard?.Data))
                {
                    config.Save(this);

                    // HACK: seriously msft, wtaf? why don't bindings work as they are documented? we use the ugly
                    // HACK: "Reinsert" hack to cause the ListView to reload. There appears to be some kinda race
                    // HACK: going on though, so put the reinsert on the dispatch queue with low priority.
                    //
                    DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                    {
                        ConfigList.Reinsert(config);
                        uiCfgListView.SelectedItem = config;
                    });
                }
            }
        }

        /// <summary>
        /// rename command: prompt for a new name and rename the selected configuration.
        /// </summary>
        private void CmdRename_Click(object sender, RoutedEventArgs args)
        {
            if (uiCfgListView.SelectedItem is IConfiguration config)
                PromptForConfigName("Rename Configuration", "Enter a new name for the configuration:", config.Name,
                                    RenameConfigNameOpHandler);
        }

        /// <summary>
        /// delete command: put up a confirmation dialog and delete the selected configuration if confirmed.
        /// </summary>
        private async void CmdDelete_Click(object sender, RoutedEventArgs args)
        {
            if (uiCfgListView.SelectedItem is IConfiguration config)
            {
                ContentDialogResult result = await Utilities.Message2BDialog(
                    Content.XamlRoot,
                    "Delete Configuration?",
                    $"Are you sure you want to delete the configuration “{config.Name}”? This action cannot be undone.",
                    "Delete"
                );
                if (result == ContentDialogResult.Primary)
                {
                    ConfigList.Delete(config);
                    RebuildInterfaceState();

                    Settings.LastConfigFilenameSelection = "";
                }
            }
        }

        /// <summary>
        /// per-row delete button: confirm and delete the configuration for the row whose button was
        /// pressed (the button's data context is the row's IConfiguration).
        /// </summary>
        private async void CmdDeleteRow_Click(object sender, RoutedEventArgs args)
        {
            if ((sender as FrameworkElement)?.DataContext is IConfiguration config)
            {
                ContentDialogResult result = await Utilities.Message2BDialog(
                    Content.XamlRoot,
                    "Delete Configuration?",
                    $"Are you sure you want to delete the configuration “{config.Name}”? This action cannot be undone.",
                    "Delete"
                );
                if (result == ContentDialogResult.Primary)
                {
                    ConfigList.Delete(config);
                    RebuildInterfaceState();

                    Settings.LastConfigFilenameSelection = "";
                }
            }
        }

        /// <summary>
        /// delete selected command: delete every displayed configuration whose row checkbox is checked,
        /// after a single confirmation. no-op (with a note) if nothing is checked.
        /// </summary>
        private async void CmdDeleteSelected_Click(object sender, RoutedEventArgs args)
        {
            List<IConfiguration> marked = new();
            foreach (IConfiguration config in ConfigList.ConfigsFiltered)
                if (config.IsCheckedForDelete)
                    marked.Add(config);

            if (marked.Count == 0)
            {
                await Utilities.Message1BDialog(Content.XamlRoot, "Delete Selected Configuration(s)",
                    "No configurations are checked. Check the box next to a configuration to mark it for deletion.");
                return;
            }

            ContentDialogResult result = await Utilities.Message2BDialog(
                Content.XamlRoot,
                "Delete Selected Configurations?",
                $"Are you sure you want to delete all selected profiles? This will permanently delete {marked.Count} configuration(s) and cannot be undone.",
                "Delete"
            );
            if (result == ContentDialogResult.Primary)
            {
                foreach (IConfiguration config in marked)
                    ConfigList.Delete(config);
                RebuildInterfaceState();

                Settings.LastConfigFilenameSelection = "";
            }
        }

        /// <summary>
        /// favorite command: toggle favorite status of selected configuration.
        /// </summary>
        private void CmdFavorite_Click(object sender, RoutedEventArgs args)
        {
            IConfiguration config = (IConfiguration)uiCfgListView.SelectedItem;
            config.IsFavorite = !config.IsFavorite;
            config.Save();
            ConfigList.FilterConfigs(ConfigFilterBox.Text, true);
        }

        /// <summary>
        /// import command: prompt for a configuration name and import file, deserialize a new configuration from the
        /// specified .jafdtc file.
        /// </summary>
        private async void CmdImport_Click(object sender, RoutedEventArgs args)
        {
            try
            {
                IConfiguration config = await ExchangeConfigUIHelper.ImportFile(Content.XamlRoot, ConfigList);
                if (config != null)
                    uiCfgListView.SelectedItem = config;
            }
            catch (Exception ex)
            {
                FileManager.Log($"ConfigurationListPage:CmdImport_Click exception {ex}");
                await Utilities.Message1BDialog(Content.XamlRoot, "Import Failed", "Unable to import into a new configuration.");
            }
        }

        /// <summary>
        /// export command: prompt for a filename, serialize the selected configuration to json, and write it to the
        /// specified .jafdtc file.
        /// </summary>
        private async void CmdExport_Click(object sender, RoutedEventArgs argse)
        {
            IConfiguration configClean = ((IConfiguration)uiCfgListView.SelectedItem).Clone();
            configClean.ResetUID();
            configClean.UnlinkSystem(null);

            bool? isSuccess = await ExchangeConfigUIHelper.ExportFile(Content.XamlRoot, configClean);
            if (isSuccess == false)
                await Utilities.Message1BDialog(Content.XamlRoot, "Export Failed", "Unable to export the configuration.");
        }

        /// <summary>
        /// upload command: send the selected configuration to the jet.
        /// </summary>
        private void CmdLoadJet_Click(object sender, RoutedEventArgs args)
        {
            CurApp.UploadConfigurationToJet((IConfiguration)uiCfgListView.SelectedItem);
        }

        /// <summary>
        /// focus dcs command: bring dcs to the foreground and give it focus.
        /// </summary>
        private void CmdFocusDCS_Click(object sender, RoutedEventArgs args)
        {
            // TODO: reset cockpit "always on top" control to "not always on top" (eg, FLIR GAIN/LVL/AUTO in viper)?
            CurApp.Window.AppWindow.MoveInZOrderAtBottom();
            Process[] arrProcesses = Process.GetProcessesByName("DCS");
            if (arrProcesses.Length > 0)
            {
                IntPtr ipHwnd = arrProcesses[0].MainWindowHandle;
                Thread.Sleep(100);
                SetForegroundWindow(ipHwnd);
            }
        }

        /// <summary>
        /// pilots dbase command: navigate to the pilot editor page to edit pilots.
        /// </summary>
        private void CmdPilots_Click(object sender, RoutedEventArgs args)
        {
            if (!IsNavPending)
            {
                IsNavPending = true;
                MainWindow mainWindow = (MainWindow)(Application.Current as JAFDTC.App)?.Window;
                mainWindow.SetConfigFilterBoxVisibility(Visibility.Collapsed);
                Frame.Navigate(typeof(EditPilotsPage), null, new DrillInNavigationTransitionInfo());
            }
        }

        /// <summary>
        /// points of interest dbase command: navigate to the points of interest editor page to edit pois.
        /// </summary>
        private void CmdPoI_Click(object sender, RoutedEventArgs args)
        {
            if (!IsNavPending)
            {
                IsNavPending = true;
                MainWindow mainWindow = (MainWindow)(Application.Current as JAFDTC.App)?.Window;
                mainWindow.SetConfigFilterBoxVisibility(Visibility.Collapsed);
                Frame.Navigate(typeof(EditPointsOfInterestPage), null, new DrillInNavigationTransitionInfo());
            }
        }

        /// <summary>
        /// threat dbase command: navigate to the threat database editor page to edit threats.
        /// </summary>
        private void CmdThreat_Click(object sender, RoutedEventArgs args)
        {
            if (!IsNavPending)
            {
                IsNavPending = true;
                MainWindow mainWindow = (MainWindow)(Application.Current as JAFDTC.App)?.Window;
                mainWindow.SetConfigFilterBoxVisibility(Visibility.Collapsed);
                Frame.Navigate(typeof(EditThreatsPage), null, new DrillInNavigationTransitionInfo());
            }
        }

        /// <summary>
        /// settings command: manage the settings dialog, updating the actual settings or handling lua support
        /// as necessary.
        /// </summary>
        private async void CmdSettings_Click(object sender, RoutedEventArgs args)
        {
            MainWindow mainWindow = (MainWindow)(Application.Current as JAFDTC.App)?.Window;

            SettingsDialog dialog = new()
            {
                XamlRoot = Content.XamlRoot,
            };
            ContentDialogResult result = await dialog.ShowAsync();
            if (dialog.IsLuaInstallRequested)
            {
                result = ContentDialogResult.Primary;
                Settings.IsSkipDCSLuaInstall = false;
                mainWindow.Sploosh(DCSLuaManager.LuaCheck());
            }
            else if (dialog.ISLuaUninstallRequested)
            {
                result = ContentDialogResult.Primary;
                await Utilities.Message1BDialog(Content.XamlRoot, "Sad Trombone", "Not yet supported, you'll have to do it the old-fashioned way...");
                foreach (string dcsPath in Settings.VersionDCSLua.Keys)
                    DCSLuaManager.UninstallLua(dcsPath);
                Settings.IsSkipDCSLuaInstall = false;
            }
            if (result == ContentDialogResult.Primary)
            {
                Settings.WingName = dialog.WingName;
                Settings.Callsign = dialog.Callsign;
                Settings.UploadFeedback = dialog.UploadFeedback;
                Settings.IsNavPtImportIgnoreAirframe = dialog.IsNavPtImportIgnoreAirframe;
                Settings.IsAlwaysOnTop = dialog.IsAppOnTop;
                ((OverlappedPresenter)CurApp.Window.AppWindow.Presenter).IsAlwaysOnTop = Settings.IsAlwaysOnTop;
                Settings.IsNewVersCheckDisabled = dialog.IsNewVersCheckDisabled;

                // data folder change is done last so the copy includes the settings saved above. it takes effect
                // when jafdtc restarts.
                if (dialog.NewDataDirPath != null)
                {
                    string error = null;
                    if (FileManager.ChangeDataDirPath(dialog.NewDataDirPath, dialog.CopyDataFiles, out error))
                    {
                        await Utilities.Message1BDialog(Content.XamlRoot, "Data Folder Changed",
                                                        "JAFDTC will now close. Start it again to use the new data folder.");
                        Application.Current.Exit();
                        return;
                    }
                    await Utilities.Message1BDialog(Content.XamlRoot, "Data Folder Not Changed", error);
                }
            }
            RebuildInterfaceState();
        }

        /// <summary>
        /// about command: aboot box for what's this aboot?
        /// </summary>
        private async void CmdAbout_Click(object sender, RoutedEventArgs args)
        {
            // ----- DART-style About: navy gradient title bar + gray body -----

            ContentDialog dialog = new();

            // title bar: navy gradient, white title, close (x) button  (mirrors DART .mtitle)
            LinearGradientBrush titleGrad = new()
            {
                StartPoint = new Windows.Foundation.Point(0, 0.5),
                EndPoint = new Windows.Foundation.Point(1, 0.5)
            };
            titleGrad.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x0A, 0x24, 0x6A), Offset = 0.0 });
            titleGrad.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x3A, 0x6E, 0xA5), Offset = 0.55 });
            titleGrad.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0xA6, 0xCA, 0xF0), Offset = 1.0 });

            TextBlock titleText = new()
            {
                Text = "About JAFDTC",
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                FontSize = 13,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9, 0, 0, 0)
            };
            Grid.SetColumn(titleText, 0);

            Button titleClose = new()
            {
                Content = "×",
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Width = 26, Height = 20, Padding = new Thickness(0), MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 4, 0),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xC0, 0xC0, 0xC0)),
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black),
                CornerRadius = new CornerRadius(0)
            };
            titleClose.Click += (s, e) => dialog.Hide();
            Grid.SetColumn(titleClose, 1);

            Grid titleGrid = new() { Height = 28 };
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.Children.Add(titleText);
            titleGrid.Children.Add(titleClose);

            Border titleBar = new() { Background = titleGrad, Child = titleGrid };

            // header: logo + title + subtitle (grid so the subtitle wraps instead of clipping)
            Image logo = new()
            {
                Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/JAFDTC_Icon.png")),
                Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 14, 0)
            };
            Grid.SetColumn(logo, 0);

            StackPanel headerText = new() { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
            headerText.Children.Add(new TextBlock
            {
                Text = $"JAFDTC {Settings.VersionJAFDTC}",
                FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x0A, 0x1A, 0xA0))
            });
            headerText.Children.Add(new TextBlock
            {
                Text = $"Just Another #%*@^!& DTC - {Settings.VersionJAFDTC} (442 vWG build)",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x33, 0x33, 0x33))
            });
            Grid.SetColumn(headerText, 1);

            Grid header = new() { Margin = new Thickness(0, 0, 0, 12) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.Children.Add(logo);
            header.Children.Add(headerText);

            // body narrative with links (DART blue)
            SolidColorBrush linkBlue = new(Windows.UI.Color.FromArgb(0xFF, 0x0A, 0x1A, 0xA0));
            TextBlock tb = new() { TextWrapping = TextWrapping.Wrap };
            tb.Inlines.Add(new Run { Text = "JAFDTC simulates the ability to upload data typically saved on a data transfer cartridge (DTC) into a DCS module during start-up." });
            tb.Inlines.Add(new LineBreak()); tb.Inlines.Add(new LineBreak());

            Hyperlink linkJAFDTC = new() { NavigateUri = new Uri("https://github.com/Snoopy-442vWG/JAFDTC/releases"), Foreground = linkBlue };
            linkJAFDTC.Inlines.Add(new Run { Text = "JAFDTC (442 vWG build)" });
            tb.Inlines.Add(linkJAFDTC);
            tb.Inlines.Add(new Run { Text = " is free software released under " });
            Hyperlink linkGpl = new() { NavigateUri = new Uri("https://www.gnu.org/licenses/gpl-3.0.html"), Foreground = linkBlue };
            linkGpl.Inlines.Add(new Run { Text = "GPLv3" });
            tb.Inlines.Add(linkGpl);
            tb.Inlines.Add(new Run { Text = " - plan, share, and enjoy." });
            tb.Inlines.Add(new LineBreak()); tb.Inlines.Add(new LineBreak());

            tb.Inlines.Add(new Run { Text = "Standing on the shoulders of DCS-DTC, DCSWE, and other tools with a big thank you to Raven, fizzle, Rage, and the developers of the 51st VFW fork the 442 vWG build is brought to you by the 442nd Virtual Wing built with " });
            Hyperlink linkClaude = new() { NavigateUri = new Uri("https://www.anthropic.com/claude"), Foreground = linkBlue };
            linkClaude.Inlines.Add(new Run { Text = "Claude" });
            tb.Inlines.Add(linkClaude);
            tb.Inlines.Add(new Run { Text = " - visit our Discord at " });
            Hyperlink linkDiscord = new() { NavigateUri = new Uri("https://discord.gg/442vwg"), Foreground = linkBlue };
            linkDiscord.Inlines.Add(new Run { Text = "https://discord.gg/442vwg" });
            tb.Inlines.Add(linkDiscord);
            tb.Inlines.Add(new Run { Text = "." });
            tb.Inlines.Add(new LineBreak()); tb.Inlines.Add(new LineBreak());

            tb.Inlines.Add(new Run { Text = "The companion application DART (A-10C Delivery Analysis & Ref Tool) can be downloaded " });
            Hyperlink linkDart = new() { NavigateUri = new Uri("https://github.com/Snoopy-442vWG/DART/releases"), Foreground = linkBlue };
            linkDart.Inlines.Add(new Run { Text = "here" });
            tb.Inlines.Add(linkDart);
            tb.Inlines.Add(new Run { Text = "." });

            StackPanel bodyPanel = new() { Padding = new Thickness(18, 14, 18, 16) };
            bodyPanel.Children.Add(header);
            bodyPanel.Children.Add(tb);

            StackPanel root = new()
            {
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xC0, 0xC0, 0xC0)),
                MaxWidth = 560
            };
            root.Children.Add(titleBar);
            root.Children.Add(bodyPanel);

            dialog.XamlRoot = Content.XamlRoot;
            dialog.Content = root;
            dialog.Padding = new Thickness(0);
            dialog.PrimaryButtonText = "OK";
            dialog.DefaultButton = ContentDialogButton.Primary;
            await dialog.ShowAsync(ContentDialogPlacement.Popup);
        }

        // ---- configuration list ------------------------------------------------------------------------------------

        /// <summary>
        /// config list right-click: open the context menu at the click location and handle any commands.
        /// </summary>
        private void CfgListView_RightTapped(object sender, RightTappedRoutedEventArgs args)
        {
            ListView listView = (ListView)sender;
            IConfiguration config = (IConfiguration)((FrameworkElement)args.OriginalSource).DataContext;
            int index = ConfigList.ConfigsFiltered.IndexOf(config);
            if (listView.SelectedIndex != index)
            {
                listView.SelectedIndex = ConfigList.ConfigsFiltered.IndexOf(config);
                RebuildInterfaceState();
            }
            bool isJetMatched = (config != null) && (CurApp.DCSActiveAirframe == config.Airframe);
            uiCfgListCtxMenuFlyout.Items[2].IsEnabled = IsClipboardValid;                           // paste
            if (config.IsFavorite)
            {
                uiCfgListCtxMenuFlyout.Items[5].Visibility = Visibility.Collapsed;                  // add favorite
                uiCfgListCtxMenuFlyout.Items[6].Visibility = Visibility.Visible;                    // del favorite
            }
            else
            {
                uiCfgListCtxMenuFlyout.Items[5].Visibility = Visibility.Visible;                    // add favorite
                uiCfgListCtxMenuFlyout.Items[6].Visibility = Visibility.Collapsed;                  // del favorite
            }
            uiCfgListCtxMenuFlyout.Items[9].IsEnabled = CurApp.IsDCSAvailable && isJetMatched;      // load to jet
            uiCfgListCtxMenuFlyout.ShowAt(listView, args.GetPosition(listView));
        }

        /// <summary>
        /// config list double-click: open selected configuration for editing
        /// </summary>
        private void CfgListView_DoubleClick(object sender, RoutedEventArgs args)
        {
            OpenConfigurationEditor();
        }

        /// <summary>
        /// config list selection changed: update ui state such as enabled properties.
        /// </summary>
        private void CfgListView_SelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            ListView cfgList = (ListView)sender;
            CurApp.CurrentConfig = cfgList.SelectedItem as IConfiguration;
            RebuildInterfaceState();

            Settings.LastConfigFilenameSelection = (CurApp.CurrentConfig != null) ? CurApp.CurrentConfig.Filename : "";
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // events / handlers
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// check for clipboard content changes and update state as necessary.
        /// </summary>
        private async void ClipboardChangedHandler(object sender, object args)
        {
            IsClipboardValid = false;
            if (uiCfgListView.SelectedItem is IConfiguration config)
            {
                ClipboardData cboard = await General.ClipboardDataAsync();
                IsClipboardValid = config.CanAcceptPasteForSystem(cboard?.SystemTag);
            }
            RebuildInterfaceState();
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        private void AppPropertyChangedHandler(object sender, object args)
        {
            RebuildInterfaceState();
        }

        /// <summary>
        /// on navigating to this page, set up and tear down our internal and ui state.
        /// </summary>
        protected override void OnNavigatedTo(NavigationEventArgs args)
        {
            IsNavPending = false;
            if (ConfigFilterBox != null)
            {
                MainWindow mainWindow = (MainWindow)(Application.Current as JAFDTC.App)?.Window;
                mainWindow.SetConfigFilterBoxVisibility(Visibility.Visible);
            }

            if (CurConfigEditing != null)
            {
                // HACK: seriously, wtaf? why don't bindings work as they are documented? we use the ugly
                // HACK: "Reinsert" hack to cause the ListView to reload. There appears to be a race going
                // HACK: on too, so put the reinsert on the dispatch queue with low priority.
                //
                CurConfigEditing.ConfigurationUpdated();
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,() =>
                {
                    ConfigList.Reinsert(CurConfigEditing);
                    uiCfgListView.SelectedItem = CurConfigEditing;
                    CurConfigEditing = null;
                });
            }
            RebuildInterfaceState();
            base.OnNavigatedTo(args);
        }
    }
}
