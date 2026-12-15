// ********************************************************************************************************************
//
// ConfigurationPage.xaml.cs -- ui c# for configuration page that enables editing of some configuration
//
// Copyright(C) 2023-2026 ilominar/raven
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
using JAFDTC.UI.Base;
using JAFDTC.UI.Controls.Map;
using JAFDTC.Utilities;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Windows.UI;

namespace JAFDTC.UI.App
{
    /// <summary>
    /// top level airframe-independed naviagation page to edit sections of the configuration. the various editors are
    /// dynamically defined through ConfigurationEditorPage instances.
    /// </summary>
    public sealed partial class ConfigurationPage : Page
    {
        // ------------------------------------------------------------------------------------------------------------
        //
        // properties
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// AuxCommandInvoked event is raised when an aux command is invoked. the handler has a ConfigAuxCommandInfo
        /// argument that describes the command invoked.
        /// </summary>
        public event EventHandler<ConfigAuxCommandInfo> AuxCommandInvoked;

        public IConfiguration Config { get; set; }

        public IConfigurationEditor ConfigEditor { get; set; }

        public MapWindow MapWindow => CurApp.MapWindow;
        
        private JAFDTC.App CurApp { get; set; }

        private ObservableCollection<ConfigEditorPageInfo> EditorPages { get; set; }

        private ObservableCollection<ConfigAuxCommandInfo> AuxCommands { get; set; }

        private Dictionary<string, IConfiguration> UIDtoConfigMap { get; set; }

        private bool IsRefreshingNavList { get; set; }

        // ------------------------------------------------------------------------------------------------------------
        //
        // construction
        //
        // ------------------------------------------------------------------------------------------------------------

        public ConfigurationPage()
        {
            CurApp = Application.Current as JAFDTC.App;
            CurApp.PropertyChanged += App_PropertyChanged;

            InitializeComponent();

            IsRefreshingNavList = false;
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // map window support
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// TODO: document
        /// </summary>
        public void SetupMapWindow(bool isWindowActive, bool isForceRebuild = false)
        {
            object editorPage = ((Frame)uiNavSplitView.Content).Content;

            if ((CurApp.MapWindow == null) || isForceRebuild)
            {
                ConfigEditor.SetupMapWindow();
                //
                // NOTE: the configuration editor is expected to implement IMapControlMarkerExplainer.
                //
                CurApp.MapWindow?.MarkerExplainer = (IMapControlMarkerExplainer)ConfigEditor;
                if (editorPage.GetType().IsAssignableTo(typeof(IMapControlVerbHandler)))
                    CurApp.MapWindow?.RegisterMapControlVerbObserver((IMapControlVerbHandler)editorPage);
                else if (ConfigEditor.GetType().IsAssignableTo(typeof(IMapControlVerbHandler)))
                    CurApp.MapWindow?.RegisterMapControlVerbObserver((IMapControlVerbHandler)ConfigEditor);
            }
            if (isWindowActive)
                CurApp.MapWindow.Activate();
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        public void ClearMapWindow()
        {
            MapWindow mapWind = CurApp.MapWindow;

            object editorPage = ((Frame)uiNavSplitView.Content).Content;
            if ((editorPage != null) && editorPage.GetType().IsAssignableTo(typeof(IMapControlVerbHandler)))
                mapWind?.UnregisterMapControlVerbObserver((IMapControlVerbHandler)editorPage);

            Config.LastMapSetup = mapWind?.MapSetup;

            mapWind?.ClearMapContent();
            mapWind?.MarkerExplainer = null;
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // ui support
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// force the rebuild of the icon in the system list for the editor identified by ConfigEditorPageInfo.
        /// </summary>
        public void ForceSystemListIconRebuild(ConfigEditorPageInfo info)
        {
            Color iconFg = ((SolidColorBrush)info.EditorPageIconFg).Color;
            Color badgeFg = ((SolidColorBrush)info.EditorPageBadgeFg).Color;
            RebuildIconForeground(info);

            if ((((SolidColorBrush)info.EditorPageIconFg).Color != iconFg) ||
                (((SolidColorBrush)info.EditorPageBadgeFg).Color != badgeFg))
            {
                // HACK: this is a total hack as bindings don't seem to work the way they are supposed to; e.g.,
                // HACK: as in
                // HACK: https://stackoverflow.com/questions/59473945/update-display-of-one-item-in-a-listviews-observablecollection/59506197#59506197
                // HACK: There appears to be some kinda race going on though, so put the reinsert on the dispatch
                // HACK: queue with low priority.
                //
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    IsRefreshingNavList = true;
                    int index = uiNavListEditors.SelectedIndex;
                    EditorPages[EditorPages.IndexOf(info)] = info;
                    uiNavListEditors.SelectedIndex = index;
                    IsRefreshingNavList = false;
                });
            }
        }

        /// <summary>
        /// force the rebuild of the icon in the system list for the editor identified by a system tag.
        /// </summary>
        public void ForceSystemListIconRebuild(string systemTag)
        {
            foreach (ConfigEditorPageInfo info in EditorPages)
                if (info.Tag == systemTag)
                {
                    ForceSystemListIconRebuild(info);
                    break;
                }
        }

        /// <summary>
        /// switch the editor over to the system with the specified tag.
        /// </summary>
        public void SwitchToEditorForSystem(string systemTag)
        {
            for (int index = 0; index < EditorPages.Count; index++)
                if (EditorPages[index].Tag == systemTag)
                {
                    uiNavListEditors.SelectedIndex = index;
                    break;
                }
        }

        /// <summary>
        /// rebuild the editor icon foregrounds to implement the link/unlink badge on the editor icon.
        /// </summary>
        private void RebuildIconForeground(ConfigEditorPageInfo info)
        {
            info.EditorPageIconFg = (Config.IsDefault(info.Tag))
                                    ? (SolidColorBrush)Resources["EditorListIconNormalBrush"]
                                    : (SolidColorBrush)Resources["EditorListIconHighlightBrush"];
            info.EditorPageBadgeFg = (Config.IsLinked(info.Tag))
                                    ? new SolidColorBrush(Color.FromArgb(0xFF, 0xB8, 0x86, 0x0B))       // DarkGoldenrod
                                    : new SolidColorBrush(Color.FromArgb(0x00, 0x00, 0x00, 0x00));      // Transparent
        }

        /// <summary>
        /// rebuild the user interface state in response to a state change.
        /// </summary>
        private void RebuildInterfaceState()
        {
            foreach (ConfigEditorPageInfo info in EditorPages)
                RebuildIconForeground(info);

            if (CurApp.IsDCSAvailable && (CurApp.DCSActiveAirframe == Config.Airframe) && !CurApp.IsDCSUploadInFlight)
            {
                uiNavListLoadToJet.IsItemClickEnabled = true;
                uiIconLoadToJet.Glyph = "\xE709";
                uiIconLoadToJet.Foreground = (SolidColorBrush)Resources["ItemEnabled"];
                uiTextLoadToJet.Foreground = (SolidColorBrush)Resources["ItemEnabled"];
                uiBorderLoadToJet.Background = (SolidColorBrush)Resources["LoadJetFillEnabled"];
            }
            else
            {
                uiNavListLoadToJet.IsItemClickEnabled = false;
                uiIconLoadToJet.Glyph = (CurApp.IsDCSUploadInFlight) ? "\xEB4C" : "\xE709";
                uiIconLoadToJet.Foreground = (SolidColorBrush)Resources["ItemDisabled"];
                uiTextLoadToJet.Foreground = (SolidColorBrush)Resources["ItemDisabled"];
                uiBorderLoadToJet.Background = (SolidColorBrush)Resources["LoadJetFillDisabled"];
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // ui interactions
        //
        // ------------------------------------------------------------------------------------------------------------

        // ---- buttons -----------------------------------------------------------------------------------------------

        /// <summary>
        /// back button click: navigate back to the configuration list, closing any open auxiliary  windows.
        /// </summary>
        private void HdrBtnBack_Click(object sender, RoutedEventArgs args)
        {
            Frame.GoBack();
        }

        /// <summary>
        /// export button: prompt for a filename, serialize the selected configuration to json, and write it to the
        /// specified .jafdtc file.
        /// </summary>
        private async void HdrBtnExport_Click(object sender, RoutedEventArgs args)
        {
            bool? isSuccess = await ExchangeConfigUIHelper.ExportFile(Content.XamlRoot, Config);
            if (isSuccess == false)
                await Utilities.Message1BDialog(Content.XamlRoot, "Export Failed", "Unable to export the configuration.");
        }

        /// <summary>
        /// copy click: serialize the selected system and copy it to the clipboard.
        /// </summary>
        private void CmdCopy_Click(object sender, RoutedEventArgs args)
        {
            if (uiNavListEditors.SelectedItem is ConfigEditorPageInfo info)
                General.DataToClipboard(info.Tag, Config.Serialize(info.Tag));
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        private async void CmdPaste_Click(object sender, RoutedEventArgs args)
        {
            if (uiNavListEditors.SelectedItem is ConfigEditorPageInfo info)
            {
                ClipboardData cboard = await General.ClipboardDataAsync();
                if (Config.CanAcceptPasteForSystem(cboard?.SystemTag, info.Tag) &&
                    Config.Deserialize(cboard?.SystemTag, cboard?.Data))
                {
                    Config.Save(info);
                }
            }
        }

        /// <summary>
        /// reset click: reset the avionics component to their default values if the user confirms. updates will be
        /// persisted to storage.
        /// </summary>
        private async void CmdReset_Click(object sender, RoutedEventArgs args)
        {
            if (uiNavListEditors.SelectedItem is ConfigEditorPageInfo info)
            {
                ContentDialogResult result = await Utilities.Message2BDialog(
                    Content.XamlRoot,
                    "Reset Configuration?",
                    "Are you sure you want to reset this to avionics defaults? This action cannot be undone.",
                    "Reset"
                );
                if (result == ContentDialogResult.Primary)
                {
                    ISystem system = Config.SystemForTag(info.Tag);
                    if (system != null)
                    {
                        system.Reset();
                        Config.Save(info);
                    }
                }
            }
        }

        // ---- editor list -------------------------------------------------------------------------------------------

        /// <summary>
        /// nav left panel selection change: navigate to the corresponding editor page.
        ///
        /// NavigationEventArgs.Parameter will be the configuaration object conforming to IConfiguration.
        /// </summary>
        private void NavListEditors_SelectionChanged(object sender, RoutedEventArgs args)
        {
            ConfigEditorPageInfo info = (ConfigEditorPageInfo)uiNavListEditors.SelectedItem;
            if (!IsRefreshingNavList && (info != null))
            {
                Frame navFrame = uiNavSplitView.Content as Frame;
                object editorPage = navFrame.Content;

                if ((editorPage != null) && editorPage.GetType().IsAssignableTo(typeof(IMapControlVerbHandler)))
                    CurApp.MapWindow?.UnregisterMapControlVerbObserver((IMapControlVerbHandler)editorPage);
                else if ((editorPage != null) && ConfigEditor.GetType().IsAssignableTo(typeof(IMapControlVerbHandler)))
                    CurApp.MapWindow?.UnregisterMapControlVerbObserver((IMapControlVerbHandler)ConfigEditor);

                if (navFrame.CanGoBack)
                    navFrame.GoBack();

                ConfigEditorPageNavArgs navArgs = new(this, Config, info.EditorHelperType, UIDtoConfigMap, uiHdrBtnBack);
                navFrame.Navigate(info.EditorPageType, navArgs);

                editorPage = navFrame.Content;
                if ((editorPage != null) && editorPage.GetType().IsAssignableTo(typeof(IMapControlVerbHandler)))
                    CurApp.MapWindow?.RegisterMapControlVerbObserver((IMapControlVerbHandler)editorPage);
                else if ((editorPage != null) && ConfigEditor.GetType().IsAssignableTo(typeof(IMapControlVerbHandler)))
                    CurApp.MapWindow?.RegisterMapControlVerbObserver((IMapControlVerbHandler)ConfigEditor);

                if (uiNavListEditors.SelectedIndex != Config.LastSystemEdited)
                {
                    Config.AfterSystemEditorCompletes(EditorPages[Config.LastSystemEdited].Tag);
                }
                Config.LastSystemEdited = uiNavListEditors.SelectedIndex;
                //
                // we don't do this through Config.Save() here to avoid some notifications that are not needed.
                // just save explicitly through file manager.
                //
                FileManager.SaveConfigurationFile(Config);
            }
        }

        /// <summary>
        /// nav list right-click: pull up and handle the context menu for the editor list.
        /// </summary>
        private async void NavListEditors_RightTapped(object sender, RightTappedRoutedEventArgs args)
        {
            ListView listView = (ListView)sender;
            ConfigEditorPageInfo info = (ConfigEditorPageInfo)((FrameworkElement)args.OriginalSource).DataContext;
            if (uiNavListEditors.SelectedItem != info)
            {
                listView.SelectedItem = info;
                RebuildInterfaceState();
            }

            uiNavListEditorsCtxMenuFlyout.Items[0].IsEnabled = false;                   // copy
            uiNavListEditorsCtxMenuFlyout.Items[1].IsEnabled = false;                   // paste
            uiNavListEditorsCtxMenuFlyout.Items[3].IsEnabled = false;                   // reset

            // NOTE: make sure the child editor has not done further navigation (if it has, it should have disabled
            // NOTE: the header back button). this allows us to avoid rewinding the child's nav stack on reset/paste
            // NOTE: and avoids some confusion with what copy/paste means.
            //
            if (uiHdrBtnBack.IsEnabled && (info == null))
            {
                ClipboardData cboard = await General.ClipboardDataAsync();
                bool isPasteValid = (cboard != null) && Config.CanAcceptPasteForSystem(cboard.SystemTag);

                uiNavListEditorsCtxMenuFlyout.Items[1].IsEnabled = isPasteValid;        // paste
            }
            else if (uiHdrBtnBack.IsEnabled && (info != null))
            {
                ClipboardData cboard = await General.ClipboardDataAsync();
                bool isPasteValid = (cboard != null) && Config.CanAcceptPasteForSystem(cboard.SystemTag, info.Tag);
                bool isDefault = Config.IsDefault(info.Tag);

                uiNavListEditorsCtxMenuFlyout.Items[0].IsEnabled = !isDefault;          // copy
                uiNavListEditorsCtxMenuFlyout.Items[1].IsEnabled = isPasteValid;        // paste
                uiNavListEditorsCtxMenuFlyout.Items[3].IsEnabled = !isDefault;          // reset
            }
            uiNavListEditorsCtxMenuFlyout.ShowAt(listView, args.GetPosition(listView));
        }

        // ---- aux command list --------------------------------------------------------------------------------------

        /// <summary>
        /// handle an auxiliary  command by invoking the editor's HandleAuxCommand method. rebuild the contents of
        /// the aux command list if requested. raises an AuxCommandInvoked event.
        /// </summary>
        private void NavListAuxCmd_ItemClick(object sender, ItemClickEventArgs args)
        {
            if (ConfigEditor.HandleAuxCommand(this, (ConfigAuxCommandInfo)args.ClickedItem))
            {
                AuxCommands = ConfigEditor.ConfigAuxCommandInfo;
                uiNavListAuxCmd.ItemsSource = AuxCommands;
            }
        }

        /// <summary>
        /// called from a IConfigEditor.HandleAuxCommand once processing has finished if the handler wants the
        /// configuration page to raise a AuxCommandInvoked event to inform subscribers that the specified aux command
        /// has completed.
        /// </summary>
        public void RaiseAuxCommandInvoked(ConfigAuxCommandInfo cmd)
        {
            AuxCommandInvoked?.Invoke(this, cmd);
        }

        // ---- load to jet command list ------------------------------------------------------------------------------

        /// <summary>
        /// to jet button click: upload the current configuration to the jet.
        /// </summary>
        private void NavListLoadToJet_ItemClick(object sender, ItemClickEventArgs args)
        {
            CurApp.UploadConfigurationToJet(Config);
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // events
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// when configuration is saved, rebuild the interface state to catch up with any changes.
        /// </summary>
        private void ConfigurationSavedHandler(object sender, ConfigurationSavedEventArgs args)
        {
            ConfigEditorPageInfo modifiedInfo = null;
            if (args.InvokedBy.GetType() == typeof(ConfigEditorPageInfo))
            {
                modifiedInfo = (ConfigEditorPageInfo)args.InvokedBy;
            }
            else
            {
                foreach (ConfigEditorPageInfo info in EditorPages)
                    if (info.EditorPageType == args.InvokedBy.GetType())
                    {
                        modifiedInfo = info;
                        break;
                    }
            }
            if ((modifiedInfo != null) && !CurApp.IsAppShuttingDown)
                ForceSystemListIconRebuild(modifiedInfo);
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        private void App_PropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            RebuildInterfaceState();
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // navigation events
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// on navigating to/from this page, set up and tear down our internal and ui state based on the configuration
        /// we are editing.
        /// </summary>
        protected override void OnNavigatedTo(NavigationEventArgs args)
        {
            ConfigEditorPageNavArgs navArgs = (ConfigEditorPageNavArgs)args.Parameter;
            Config = navArgs.Config;
            UIDtoConfigMap = navArgs.UIDtoConfigMap;
            ConfigEditor = ConfigurationEditorBase.Factory(Config, this);

            Config.ConfigurationSaved += ConfigurationSavedHandler;

            EditorPages = ConfigEditor.ConfigEditorPageInfo;
            AuxCommands = ConfigEditor.ConfigAuxCommandInfo;
            uiNavListEditors.SelectedIndex = Config.LastSystemEdited;
            uiHdrTxtConfigName.Text = Config.Name;
            uiHdrTxtConfigIsFav.Visibility = (Config.IsFavorite) ? Visibility.Visible : Visibility.Collapsed;
            uiNavTxtAirframeName.Text = Globals.AirframeNames[Config.Airframe];
            string afIcon = Config.Airframe switch
            {
                JAFDTC.Models.Core.AirframeTypes.A10C => "af_a10c_w.png",
                JAFDTC.Models.Core.AirframeTypes.AH64D => "af_ah64d_w.png",
                JAFDTC.Models.Core.AirframeTypes.C130J => "af_c130j_w.png",
                JAFDTC.Models.Core.AirframeTypes.CH47F => "af_ch47f_w.png",
                JAFDTC.Models.Core.AirframeTypes.F15E => "af_f15e_w.png",
                JAFDTC.Models.Core.AirframeTypes.FA18C => "af_f18c_w.png",
                _ => null
            };
            if (afIcon != null)
            {
                uiNavImgAirframe.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(
                    new Uri($"ms-appx:///Assets/{afIcon}"));
                uiNavImgAirframe.Visibility = Visibility.Visible;
            }
            else
            {
                uiNavImgAirframe.Visibility = Visibility.Collapsed;
            }

            // create a new frame to hold the editors and replace the split view content with the frame. setting
            // SelectedIndex above will trigger NavListEditors_SelectionChanged() and cause navigation to happen.
            //
            uiNavSplitView.Content = new Frame();

            if (CurApp.MapWindow != null)
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => SetupMapWindow(false, true));

            RebuildInterfaceState();

            base.OnNavigatedTo(args);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs args)
        {
            ClearMapWindow();

            Config.ConfigurationSaved -= ConfigurationSavedHandler;

            Config.AfterSystemEditorCompletes(EditorPages[Config.LastSystemEdited].Tag);

            base.OnNavigatedFrom(args);
        }
    }
}
