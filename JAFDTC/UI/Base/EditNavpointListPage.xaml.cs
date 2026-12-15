// ********************************************************************************************************************
//
// EditNavpointListPage.cs : ui c# for general navigation point list editor page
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
using JAFDTC.Models.Base;
using JAFDTC.Models.DCS;
using JAFDTC.Models.POI;
using JAFDTC.UI.App;
using JAFDTC.UI.Controls.Map;
using JAFDTC.Utilities;
using JAFDTC.Utilities.Networking;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Windows.ApplicationModel.DataTransfer;
using static JAFDTC.Utilities.Networking.WyptCaptureDataRx;

namespace JAFDTC.UI.Base
{
    /// <summary>
    /// system editor page to present a list of navigation points to the user and allow individual navpoints to be
    /// edited and manipulated. this is a general-purpose class that is instatiated in combination with a
    /// IEditNavpointListHelper class to provide airframe-specific specialization.
    /// 
    /// using IEditNavpointListHelper, this class can support other navigation point systems that go beyond the basic
    /// functionality in NavpointInfoBase and NavpointSystemBase.
    /// </summary>
    public sealed partial class EditNavpointListPage : SystemEditorPageBase, IMapControlVerbHandler
    {
        // ------------------------------------------------------------------------------------------------------------
        //
        // properties
        //
        // ------------------------------------------------------------------------------------------------------------

        // ---- overrides of base SystemEditorPage properties

        protected override SystemBase SystemConfig => null;

        protected override string SystemTag => PageHelper.SystemInfo.SystemTag;

        protected override string SystemName => PageHelper.SystemInfo.NavptName;

        protected override bool IsPageStateDefault => (EditNavpt.Count == 0);

        private IEditNavpointListPageHelper PageHelper { get; set; }

        private ObservableCollection<INavpointInfo> EditNavpt { get; set; }

        private EditNavpointPage EditNavptDetailPage { get; set; }

        private bool _isVerbEvent;
        private bool _isClipboardValid;
        private bool _isMarshalling;
        private int _captureIndex;

        // ------------------------------------------------------------------------------------------------------------
        //
        // construction
        //
        // ------------------------------------------------------------------------------------------------------------

        public EditNavpointListPage()
        {
            EditNavpt = [ ];

            InitializeComponent();
            InitializeBase(null, null, uiCtlLinkResetBtns);
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // data marshalling
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Copy data from the system configuration object to the edit object the page interacts with.
        /// </summary>
        protected override void CopyConfigToEditState()
        {
            _isMarshalling = true;
            PageHelper.CopyConfigToEdit(Config, EditNavpt);
            RenumberNavpoints();
            _isMarshalling = false;
            UpdateUIFromEditState();
        }

        /// <summary>
        /// Copy data from the edit object the page interacts with to the system configuration object and persist the
        /// updated configuration to disk.
        /// </summary>
        protected override void SaveEditStateToConfig()
        {
            _isMarshalling = true;
            RenumberNavpoints();
            if (PageHelper.CopyEditToConfig(EditNavpt, Config))
                Config.Save(this, SystemTag);
            _isMarshalling = false;
            UpdateUIFromEditState();
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // utility
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// launch the proper detail page to edit the specified navpoint.
        /// </summary>
        private void EditNavpoint(INavpointInfo navpt)
        {
            MapWindow verbMirror = NavArgs.ConfigPage.MapWindow;

            SaveEditStateToConfig();
            NavArgs.BackButton.IsEnabled = false;
            this.Frame.Navigate(PageHelper.NavptEditorType,
                                PageHelper.NavptEditorArg(this, verbMirror, Config, EditNavpt.IndexOf(navpt)),
                                new SlideNavigationTransitionInfo() { Effect = SlideNavigationTransitionEffect.FromRight });
        }

        /// <summary>
        /// renumber waypoints sequentially starting from 1.
        /// </summary>
        private void RenumberNavpoints()
        {
            for (int i = 0; i < EditNavpt.Count; i++)
                EditNavpt[i].Number = i + 1;
        }

        /// <summary>
        /// update the enable state on the ui elements based on the current settings. link controls must be set up
        /// vi RebuildLinkControls() prior to calling this function.
        /// </summary>
        protected override void UpdateUICustom(bool isEditable)
        {
            JAFDTC.App curApp = Application.Current as JAFDTC.App;

            bool isFull = EditNavpt.Count >= PageHelper.SystemInfo.NavptMaxCount;
            bool isDCSListening = curApp.IsDCSAvailable && (curApp.DCSActiveAirframe == Config.Airframe);

            Utilities.SetEnableState(uiBarAdd, isEditable && !isFull);
            Utilities.SetEnableState(uiBarEdit, isEditable && (uiNavptListView.SelectedItems.Count == 1));
            Utilities.SetEnableState(uiBarCopy, isEditable && (uiNavptListView.SelectedItems.Count > 0));
            Utilities.SetEnableState(uiBarPaste, isEditable && _isClipboardValid);
            Utilities.SetEnableState(uiBarDelete, isEditable && (uiNavptListView.SelectedItems.Count > 0));

            Utilities.SetEnableState(uiCkboxExtraOption, isEditable);
            Utilities.SetEnableState(uiCkboxExtraOption2, isEditable);
            Utilities.SetEnableState(uiBarCapture, isEditable && isDCSListening);
            Utilities.SetEnableState(uiBarImport, isEditable);
            Utilities.SetEnableState(uiBarMap, (EditNavpt.Count > 0));
            Utilities.SetEnableState(uiBarImportPOIs, true);
            Utilities.SetEnableState(uiBarExportPOIs, isEditable && (EditNavpt.Count > 0));

            uiNavptListView.CanReorderItems = isEditable;
            uiNavptListView.ReorderMode = (isEditable) ? ListViewReorderMode.Enabled : ListViewReorderMode.Disabled;
        }

        protected override void ResetConfigToDefault()
        {
            PageHelper.ResetSystem(Config);

            NavArgs.ConfigPage.SetupMapWindow(false, true);
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // ui interactions
        //
        // ------------------------------------------------------------------------------------------------------------

        // ---- command bar / commands --------------------------------------------------------------------------------

        /// <summary>
        /// open navpoint button or context menu edit click: open the selected navpoint.
        /// </summary>
        private void CkboxExtraOption_Click(object sender, RoutedEventArgs args)
        {
            if (PageHelper.ExtraOptionLabel != null)
                PageHelper.SetExtraOption(Config, uiCkboxExtraOption.IsChecked == true);
            if (PageHelper.ExtraOption2Label != null)
                PageHelper.SetExtraOption2(Config, uiCkboxExtraOption2.IsChecked == true);
            Config.Save(this, PageHelper.ExtraOptionSystemTag);
        }

        private void CmdOpen_Click(object sender, RoutedEventArgs args)
        {
            if (uiNavptListView.SelectedItem is INavpointInfo navpt)
                EditNavpoint(navpt);
        }

        /// <summary>
        /// add navpoint: append a new navpoint and save the configuration.
        /// </summary>
        private async void CmdAdd_Click(object sender, RoutedEventArgs args)
        {
            MapWindow verbMirror = NavArgs.ConfigPage.MapWindow;
            bool isEmpty = (EditNavpt.Count == 0);

            Tuple<string, string> ll = await NavpointUIHelper.ProposeNewNavptLatLon(Content.XamlRoot, [.. EditNavpt ]);
            if (ll != null)
            {
                _isMarshalling = true;
                int index = PageHelper.AddNavpoint(Config);
                CopyConfigToEditState();
                EditNavpt[index].Lat = ll.Item1;
                EditNavpt[index].Lon = ll.Item2;
                SaveEditStateToConfig();
                _isMarshalling = false;

                if (isEmpty && (verbMirror != null))
                {
                    NavArgs.ConfigPage.ConfigEditor.SetupMapWindow();
                }
                else if (!isEmpty)
                {
                    MapMarkerInfo info = new(MapMarkerInfo.MarkerType.NAV_PT, PageHelper.SystemInfo.RouteNames[0],
                                             index + 1, ll.Item1, ll.Item2);
                    verbMirror?.MirrorVerbMarkerAdded(this, info);
                    verbMirror?.MirrorVerbMarkerSelected(this, info);
                }
            }
        }

        /// <summary>
        /// copy button or context menu copy click: serialize the selected navpoint to json and put the text on the
        /// clipboard.
        /// </summary>
        private void CmdCopy_Click(object sender, RoutedEventArgs args)
        {
            General.DataToClipboard(PageHelper.SystemInfo.NavptListTag,
                                    JsonSerializer.Serialize(uiNavptListView.SelectedItems, ConfigurationBase.JsonOptions));
        }

        /// <summary>
        /// paste button: deserialize the navpoints on the clipboard from json and append them to the end of the
        /// navpoint list. implicitly closes any open map window to avoid having to do the coordination/coherency
        /// thing.
        /// </summary>
        private async void CmdPaste_Click(object sender, RoutedEventArgs args)
        {
// TODO: need to check paste against maximum navpoint count
            ClipboardData cboard = await General.ClipboardDataAsync();
            if (cboard?.SystemTag == PageHelper.SystemInfo.NavptListTag)
            {
                PageHelper.PasteNavpoints(Config, cboard.Data);
                Config.Save(this, SystemTag);
                CopyConfigToEditState();
            }
        }

        /// <summary>
        /// delete button or context menu edit click: delete the selected waypoint(s), clear the selection, renumber
        /// the remaining waypoints, and save the updated configuration.
        /// </summary>
        private async void CmdDelete_Click(object sender, RoutedEventArgs args)
        {
            MapWindow verbMirror = NavArgs.ConfigPage.MapWindow;

            Debug.Assert(uiNavptListView.SelectedItems.Count > 0);

            if (await NavpointUIHelper.DeleteDialog(Content.XamlRoot, SystemName,
                                                    uiNavptListView.SelectedItems.Count))
            {
                _isMarshalling = true;
                List<int> selectedIndices = [ ];
                foreach (ItemIndexRange range in uiNavptListView.SelectedRanges)
                    for (int i = range.FirstIndex; i <= range.LastIndex; i++)
                        selectedIndices.Add(i);
                selectedIndices.Sort((a, b) => b.CompareTo(a));
                uiNavptListView.SelectedItems.Clear();
                foreach (int index in selectedIndices)
                {
                    EditNavpt.RemoveAt(index);
                    verbMirror?.MirrorVerbMarkerDeleted(this, new(MapMarkerInfo.MarkerType.NAV_PT,
                                                                  PageHelper.SystemInfo.RouteNames[0], index + 1));
                }
                verbMirror?.MirrorVerbMarkerSelected(this, new());
                _isMarshalling = false;

                SaveEditStateToConfig();
            }
        }

        /// <summary>
        /// capture command: start the ui to allow coordinate capture from the dcs ui.  implicitly closes any open map
        /// window to avoid having to do the coordination/coherency thing.
        /// </summary>
        private async void CmdCapture_Click(object sender, RoutedEventArgs args)
        {
// TODO: do this without closing the map window?
            NavArgs.ConfigPage.MapWindow?.Close();

            _captureIndex = EditNavpt.Count;
            if (EditNavpt.Count > 0)
            {
                ContentDialogResult result = await Utilities.CaptureActionDialog(Content.XamlRoot, SystemName);
                if (result != ContentDialogResult.Primary)
                    _captureIndex = (uiNavptListView.SelectedIndex >= 0) ? uiNavptListView.SelectedIndex : 0;
            }

            SaveEditStateToConfig();

            WyptCaptureDataRx.Instance.WyptCaptureDataReceived += CmdCapture_WyptCaptureDataReceived;
            await Utilities.CaptureMultipleDialog(Content.XamlRoot, SystemName);
            WyptCaptureDataRx.Instance.WyptCaptureDataReceived -= CmdCapture_WyptCaptureDataReceived;
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        private void CmdCapture_WyptCaptureDataReceived(WyptCaptureData[] wypts)
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
            {
                PageHelper.CaptureNavpoints(Config, wypts, _captureIndex);
                Config.Save(this, SystemTag);
                CopyConfigToEditState();
            });
        }

        /// <summary>
        /// import poi command: navigate to the poi list to pull in pois. implicitly closes any open map window to
        /// avoid having to do the coordination/coherency thing.
        /// </summary>
        private void CmdImportPOIs_Click(object sender, RoutedEventArgs args)
        {
// TODO: do this without closing the map window?
            NavArgs.ConfigPage.MapWindow?.Close();

            SaveEditStateToConfig();
            NavArgs.BackButton.IsEnabled = false;
            Frame.Navigate(typeof(AddNavpointsFromPOIsPage), new AddNavpointsFromPOIsPage.NavigationArg(this, Config, PageHelper),
                new SlideNavigationTransitionInfo() { Effect = SlideNavigationTransitionEffect.FromRight });
        }

        /// <summary>
        /// export poi command: copy from current navpoints to POIs. Opens modal to prompt for campaign, tags, etc.
        /// </summary>
        private void CmdExportPOIs_Click(object sender, RoutedEventArgs args)
        {
            if ((uiNavptListView.Items.Count > 0) && (uiNavptListView.SelectedItems.Count == 0))
                NavpointUIHelper.CopyNavpointsAsPoIs(Content.XamlRoot,
                                                     [.. uiNavptListView.Items.OfType<INavpointInfo>()], true);
            else if (uiNavptListView.Items.Count > 0)
                NavpointUIHelper.CopyNavpointsAsPoIs(Content.XamlRoot,
                                                     [.. uiNavptListView.SelectedItems.OfType<INavpointInfo>()], false);
        }

        /// <summary>
        /// import command: start the import flow to pull in navpoints. implicitly closes any open map window to
        /// avoid having to do the coordination/coherency thing.
        /// </summary>
        private async void CmdImport_Click(object sender, RoutedEventArgs args)
        {
// TODO: do this without closing the map window?
            NavArgs.ConfigPage.MapWindow?.Close();

            if (await NavpointUIHelper.Import(Content.XamlRoot, PageHelper.SystemInfo.AirframeType,
                                              PageHelper.NavptSystem(Config), SystemName))
            {
                Config.Save(this, SystemTag);
                CopyConfigToEditState();
            }
        }

        /// <summary>
        /// map command: if the map window is not currently open, build out the data source and so on necessary for
        /// the window and create it. otherwise, activate the window.
        /// </summary>
        private void CmdMap_Click(object sender, RoutedEventArgs args)
        {
            NavArgs.ConfigPage.SetupMapWindow(true);
        }

        // ---- navigation point list ---------------------------------------------------------------------------------

        /// <summary>
        /// steerpoint list selection change: update ui state to be consistent.
        /// </summary>
        private void NavptList_SelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            if (!_isMarshalling)
            {
                MapWindow verbMirror = NavArgs.ConfigPage.MapWindow;
                ListView listView = sender as ListView;
                if ((listView.SelectedItems.Count != 1) && !_isVerbEvent)
                {
// TODO: this will clear map window selection when we have multiple things selected in the poi list.
// TODO: this likely needs to change if multi-selection is ever supported in the map window.
                    verbMirror?.MirrorVerbMarkerSelected(this, new());
                }
                else if ((listView.SelectedItems.Count == 1) && !_isVerbEvent)
                    verbMirror?.MirrorVerbMarkerSelected(this, new(MapMarkerInfo.MarkerType.ANY,
                                                                   PageHelper.SystemInfo.RouteNames[0],
                                                                   listView.SelectedIndex + 1));
                UpdateUIFromEditState();
            }
        }

        /// <summary>
        /// steerpoint list right click: bring up the steerpoint context menu to select from.
        /// </summary>
        private void NavptList_RightTapped(object sender, RightTappedRoutedEventArgs args)
        {
            ListView listView = (ListView)sender;
            INavpointInfo navpt = (INavpointInfo)((FrameworkElement)args.OriginalSource).DataContext;
            if (!uiNavptListView.SelectedItems.Contains(navpt))
            {
                listView.SelectedItem = navpt;
                UpdateUIFromEditState();
            }

            bool isEditable = string.IsNullOrEmpty(Config.SystemLinkedTo(SystemTag));
            uiNavptListCtxMenuFlyout.Items[0].IsEnabled = false;     // edit
            uiNavptListCtxMenuFlyout.Items[1].IsEnabled = false;     // copy
            uiNavptListCtxMenuFlyout.Items[2].IsEnabled = false;     // paste
            uiNavptListCtxMenuFlyout.Items[4].IsEnabled = false;     // delete
            if (navpt == null)
            {
                uiNavptListCtxMenuFlyout.Items[2].IsEnabled = isEditable && _isClipboardValid;              // paste
            }
            else
            {
                bool isNotEmpty = (uiNavptListView.SelectedItems.Count >= 1);
                uiNavptListCtxMenuFlyout.Items[0].IsEnabled = (uiNavptListView.SelectedItems.Count == 1);   // edit
                uiNavptListCtxMenuFlyout.Items[1].IsEnabled = isEditable && isNotEmpty;                     // copy
                uiNavptListCtxMenuFlyout.Items[2].IsEnabled = isEditable && _isClipboardValid;              // paste
                uiNavptListCtxMenuFlyout.Items[4].IsEnabled = isEditable && isNotEmpty;                     // delete
            }
            uiNavptListCtxMenuFlyout.ShowAt(listView, args.GetPosition(listView));
        }

        /// <summary>
        /// steertpoint list double click: open the selected steerpoint in the editor.
        /// </summary>
        private void NavptList_DoubleTapped(object sender, RoutedEventArgs args)
        {
            if (uiNavptListView.SelectedItems.Count > 0)
                EditNavpoint((INavpointInfo)uiNavptListView.SelectedItems[0]);
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // IWorldMapControlVerbHandler
        //
        // ------------------------------------------------------------------------------------------------------------

        public string VerbHandlerTag => "EditNavpointListPage";

        /// <summary>
        /// TODO: document
        /// </summary>
        public void VerbMarkerSelected(IMapControlVerbHandler sender, MapMarkerInfo info, int param = 0)
        {
            Debug.WriteLine($"{VerbHandlerTag}:VerbMarkerSelected({param}) {info.Tag}");
            if ((info.Tag.Str != PageHelper.SystemInfo.RouteNames[0]) ||
                (info.Tag.Type == MapMarkerInfo.MarkerType.UNKNOWN))
            {
                _isVerbEvent = true;
                uiNavptListView.SelectedIndex = -1;
                _isVerbEvent = false;
            }
            else if ((info.Tag.Str == PageHelper.SystemInfo.RouteNames[0]) &&
                     (info.Tag.Type == MapMarkerInfo.MarkerType.NAV_PT))
            {
                _isVerbEvent = true;
                uiNavptListView.SelectedIndex = info.Tag.Int - 1;
                uiNavptListView.ScrollIntoView(uiNavptListView.SelectedItem);
                _isVerbEvent = false;

                EditNavptDetailPage?.ChangeToEditNavpointAtIndex(info.Tag.Int - 1);
            }
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        public void VerbMarkerOpened(IMapControlVerbHandler sender, MapMarkerInfo info, int param = 0)
        {
            Debug.WriteLine($"{VerbHandlerTag}:MarkerOpen({param}) {info.Tag}");
            if (info.Tag.Str == PageHelper.SystemInfo.RouteNames[0])
            {
                if (EditNavptDetailPage == null)
                    EditNavpoint(EditNavpt[info.Tag.Int - 1]);
                else
                    EditNavptDetailPage?.ChangeToEditNavpointAtIndex(info.Tag.Int - 1);
            }
// TODO: handle other types of markers (user pois?)
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        public void VerbMarkerUpdated(IMapControlVerbHandler sender, MapMarkerInfo info, int param = 0)
        {
            Debug.WriteLine($"{VerbHandlerTag}:VerbMarkerUpdated({param}) {info.Tag}");
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        public void VerbMarkerMoved(IMapControlVerbHandler sender, MapMarkerInfo info, int param = 0)
        {
            Debug.WriteLine($"{VerbHandlerTag}:VerbMarkerMoved({param}) {info.Tag} {info.TagAux} / {info.Lat}, {info.Lon}");
            if (info.Tag.Str == PageHelper.SystemInfo.RouteNames[0])
            {
                string alt = "";
                if (!info.TagAux.IsUnknown)
                {
                    PointOfInterest poi = PointOfInterestDbase.Instance.Find(info.TagAux.Str);
                    if (poi != null)
                    {
                        alt = poi.Elevation;
                    }
                    else
                    {
// TODO: handle other snap targets (threats?)
                    }
                }

                EditNavpt[info.Tag.Int - 1].Lat = info.Lat;
                EditNavpt[info.Tag.Int - 1].Lon = info.Lon;
                EditNavpt[info.Tag.Int - 1].Alt = alt;
                SaveEditStateToConfig();

                EditNavptDetailPage?.CopyConfigToEditIfEditingNavpointAtIndex(info.Tag.Int - 1);
            }
// TODO: handle other types of markers (user pois?)
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        public void VerbMarkerAdded(IMapControlVerbHandler sender, MapMarkerInfo info, int param = 0)
        {
            Debug.WriteLine($"{VerbHandlerTag}:VerbMarkerAdded({param}) {info.Tag} / {info.Lat}, {info.Lon}");
            if (info.Tag.Str == PageHelper.SystemInfo.RouteNames[0])
            {
                _isVerbEvent = true;
                int index = PageHelper.AddNavpoint(Config, info.Tag.Int - 1);
                CopyConfigToEditState();
                EditNavpt[index].Lat = info.Lat;
                EditNavpt[index].Lon = info.Lon;
                SaveEditStateToConfig();

                UpdateUIFromEditState();
                _isVerbEvent = false;
            }
// TODO: handle other types of markers (user pois?)
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        public void VerbMarkerDeleted(IMapControlVerbHandler sender, MapMarkerInfo info, int param = 0)
        {
            Debug.WriteLine($"{VerbHandlerTag}:VerbMarkerDeleted({param}) {info.Tag}");
            if (info.Tag.Str == PageHelper.SystemInfo.RouteNames[0])
            {
                _isVerbEvent = true;
                uiNavptListView.SelectedIndex = -1;

                EditNavpt.RemoveAt(info.Tag.Int - 1);
                SaveEditStateToConfig();

                EditNavptDetailPage?.CancelIfEditingNavpointAtIndex(info.Tag.Int - 1);

                UpdateUIFromEditState();
                _isVerbEvent = false;
            }
// TODO: handle other types of markers (user pois?)
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // handlers
        //
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// check for clipboard content changes and update state as necessary.
        /// </summary>
        private async void ClipboardChangedHandler(object sender, object args)
        {
            ClipboardData cboard = await General.ClipboardDataAsync();
            _isClipboardValid = ((cboard != null) && (cboard.SystemTag.StartsWith(PageHelper.SystemInfo.NavptListTag)));
            UpdateUIFromEditState();
        }

        /// <summary>
        /// when collection changes, renumber. just in case.
        /// </summary>
        private void CollectionChangedHandler(object sender, NotifyCollectionChangedEventArgs args)
        {
            MapWindow verbMirror = NavArgs.ConfigPage.MapWindow;

            // TODO: this is a bit of a hack since there's no clear way to know when a re-order via drag has completed
            // TODO: other than looking for these changes.
            //
            // if we're not in a verb-triggered event and marshalling, the collection change is comeing from a drag.
            // in that case, we need to mirror the changes to the collection to the other observers.
            //
            ObservableCollection<INavpointInfo> list = (ObservableCollection<INavpointInfo>)sender;
            if (!_isVerbEvent && !_isMarshalling && (args.Action == NotifyCollectionChangedAction.Add))
            {
                MapMarkerInfo info = new(MapMarkerInfo.MarkerType.NAV_PT, PageHelper.SystemInfo.RouteNames[0],
                                         args.NewStartingIndex + 1,
                                         (args.NewItems[0] as INavpointInfo).Lat, (args.NewItems[0] as INavpointInfo).Lon);
                verbMirror?.MirrorVerbMarkerAdded(this, info);
            }
            else if (!_isVerbEvent && !_isMarshalling && (args.Action == NotifyCollectionChangedAction.Remove))
            {
                MapMarkerInfo info = new(MapMarkerInfo.MarkerType.NAV_PT, PageHelper.SystemInfo.RouteNames[0],
                                         args.OldStartingIndex + 1);
                verbMirror?.MirrorVerbMarkerDeleted(this, info);
            }
            if (!_isMarshalling && (list.Count > 0))
                RenumberNavpoints();
        }

        /// <summary>
        /// TODO: document
        /// </summary>
        private void WindowActivatedHandler(object sender, WindowActivatedEventArgs args)
        {
            if ((args.WindowActivationState == WindowActivationState.PointerActivated) ||
                (args.WindowActivationState == WindowActivationState.CodeActivated))
            {
                UpdateUIFromEditState();
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        //
        // navigation events
        //
        // ------------------------------------------------------------------------------------------------------------

        // tooltips for the airframe extra-option checkboxes, keyed by the option label. falls back to
        // the label itself so the control is always tipped.
        private static readonly Dictionary<string, string> _extraOptToolTips = new()
        {
            ["Use waypoints to create flight plan"] = "Build the jet flight plan from these waypoints when the tape loads",
            ["Set Flight Plan Sequencing Mode to Manual"] = "Set CDU flight-plan sequencing to manual instead of automatic",
        };

        /// <summary>
        /// on navigating to this page, set up our internal and ui state based on the configuration we are editing.
        ///
        /// we do not use page caching here as we're just tracking the configuration state.
        /// </summary>
        protected override void OnNavigatedTo(NavigationEventArgs args)
        {
            // HACK: fixes circular dependency where base.OnNavigatedTo needs PageHelper, but PageHelper needs
            // HACK: NavArgs which are built inside base.OnNavigatedTo.
            ConfigEditorPageNavArgs navArgs = (ConfigEditorPageNavArgs)args.Parameter;
            PageHelper = (IEditNavpointListPageHelper)Activator.CreateInstance(navArgs.EditorHelperType);
            PageHelper.SetupUserInterface(navArgs.Config, uiNavptListView);

            base.OnNavigatedTo(args);

            EditNavptDetailPage = null;

            NavArgs.BackButton.IsEnabled = true;

            string extraLabel = PageHelper.ExtraOptionLabel;
            uiCkboxExtraOption.Visibility = (extraLabel == null) ? Visibility.Collapsed : Visibility.Visible;
            uiCkboxExtraOption.Content = extraLabel;
            ToolTipService.SetToolTip(uiCkboxExtraOption,
                (extraLabel != null) ? _extraOptToolTips.GetValueOrDefault(extraLabel, extraLabel) : null);
            uiCkboxExtraOption.IsChecked = (extraLabel != null) && PageHelper.GetExtraOption(Config);

            string extraLabel2 = PageHelper.ExtraOption2Label;
            uiCkboxExtraOption2.Visibility = (extraLabel2 == null) ? Visibility.Collapsed : Visibility.Visible;
            uiCkboxExtraOption2.Content = extraLabel2;
            ToolTipService.SetToolTip(uiCkboxExtraOption2,
                (extraLabel2 != null) ? _extraOptToolTips.GetValueOrDefault(extraLabel2, extraLabel2) : null);
            uiCkboxExtraOption2.IsChecked = (extraLabel2 != null) && PageHelper.GetExtraOption2(Config);

            EditNavpt.CollectionChanged += CollectionChangedHandler;
            Clipboard.ContentChanged += ClipboardChangedHandler;
            ((Application.Current as JAFDTC.App)?.Window).Activated += WindowActivatedHandler;

            ClipboardChangedHandler(null, null);
        }

        /// <summary>
        /// on navigating from this page, tear down our internal and ui state based on the configuration we are
        /// editing.
        /// </summary>
        protected override void OnNavigatedFrom(NavigationEventArgs args)
        {
            // we can navigate from here by pushing to a navpoint detail editor (EditNavpointPage) or by pushing
            // to a add poi list page (AddNavpointsFromPOIsPage). we use EditNavptDetailPage to determine when
            // we have pushed the former and not the latter so we can correctly work with any map window.
            //
            EditNavptDetailPage = args.Content as EditNavpointPage;

            EditNavpt.CollectionChanged -= CollectionChangedHandler;
            Clipboard.ContentChanged -= ClipboardChangedHandler;
            ((Application.Current as JAFDTC.App)?.Window).Activated -= WindowActivatedHandler;

            SaveEditStateToConfig();

            base.OnNavigatedFrom(args);
        }
    }
}
