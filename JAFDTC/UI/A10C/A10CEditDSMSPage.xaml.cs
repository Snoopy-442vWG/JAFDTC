// ********************************************************************************************************************
//
// A10CEditDSMSPage.cs : ui c# for warthog dsms page
//
// Copyright(C) 2024-2025 fizzle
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

using JAFDTC.UI.App;
using JAFDTC.Models.A10C;
using JAFDTC.Models.A10C.DSMS;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Text.Json;
using JAFDTC.Models;
using JAFDTC.UI.Base;

namespace JAFDTC.UI.A10C
{
    public interface IA10CDSMSEditorTab
    {
        public void DSMSEditorCopyConfigToEditState();
    }

    /// <summary>
    /// Code-behind class for the A10 DSMS editor.
    /// </summary>
    public sealed partial class A10CEditDSMSPage : SystemEditorPageBase
    {
        internal class DSMSEditorNavArgs
        {
            internal NavigationEventArgs BaseArgs { get; }
            internal ConfigEditorPageNavArgs EditorPageNavArgs { get; }
            internal A10CEditDSMSPage ParentPage { get; }

            internal DSMSEditorNavArgs(NavigationEventArgs args, A10CEditDSMSPage parentPage)
            {
                BaseArgs = args;
                EditorPageNavArgs = (ConfigEditorPageNavArgs)args.Parameter;
                ParentPage = parentPage;
            }
        }

        private const string SYSTEM_NAME = "DSMS";

        protected override SystemBase SystemConfig => ((A10CConfiguration)Config).DSMS;
        protected override string SystemTag => DSMSSystem.SystemTag;
        protected override string SystemName => SYSTEM_NAME;

        private DSMSSystem DSMSConfig => (DSMSSystem)SystemConfig;

        private DSMSEditorNavArgs _dsmsEditorNavArgs;

        public static ConfigEditorPageInfo PageInfo
            => new(DSMSSystem.SystemTag, SYSTEM_NAME, SYSTEM_NAME, Glyphs.DSMS, typeof(A10CEditDSMSPage));

        public A10CEditDSMSPage()
        {
            InitializeComponent();
            InitializeBase(null, null, uiCtlLinkResetBtns);
        }

        // ---- UI helpers -----------------------------------------------------------------------------------------

        protected override void CopyConfigToEditState()
        {
            if (DSMSContentFrame.Content != null)
                ((IA10CDSMSEditorTab)DSMSContentFrame.Content).DSMSEditorCopyConfigToEditState();
            UpdateDefaultStateIndicators();
        }

        private void UpdateDefaultStateIndicators()
        {
            bool munitionsTabIsDefault = DSMSConfig.IsLaserCodeDefault && DSMSConfig.AreAllMunitionSettingsDefault;
            if (munitionsTabIsDefault)
                uiIconMunitionTab.Visibility = Visibility.Collapsed;
            else
                uiIconMunitionTab.Visibility = Visibility.Visible;

            if (DSMSConfig.IsProfileOrderDefault)
                uiIconProfileTab.Visibility = Visibility.Collapsed;
            else
                uiIconProfileTab.Visibility = Visibility.Visible;

            uiCtlLinkResetBtns.SetResetButtonEnabled(!munitionsTabIsDefault || !DSMSConfig.IsProfileOrderDefault);
        }

        private void ConfigurationSavedHandler(object sender, ConfigurationSavedEventArgs args)
        {
            if (string.IsNullOrEmpty(args.SyncSysTag))
                CopyConfigToEditState();
            UpdateDefaultStateIndicators();
        }

        // ---- event handlers -----------------------------------------------------------------------------------------

        private void NavigationView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (ReferenceEquals(args.SelectedItem, uiMunitionTab))
                DSMSContentFrame.Navigate(typeof(A10CEditDSMSMunitionSettingsPage), _dsmsEditorNavArgs);
            else if (ReferenceEquals(args.SelectedItem, uiProfileTab))
                DSMSContentFrame.Navigate(typeof(A10CEditDSMSProfileOrderPage), _dsmsEditorNavArgs);
            else
                throw new ApplicationException("Unexpected NavigationViewItem type");
        }

        protected override void OnNavigatedTo(NavigationEventArgs args)
        {
            base.OnNavigatedTo(args);
         
            _dsmsEditorNavArgs = new DSMSEditorNavArgs(args, this);

            // snapshot the DSMS config on entry so "Revert all to previous" can restore it; show the
            // DSMS-only footer buttons and wire their actions.
            _dsmsPrevSnapshotJson = JsonSerializer.Serialize(DSMSConfig);
            uiCtlLinkResetBtns.ShowDSMSButtons(true);
            uiCtlLinkResetBtns.DoRevertToPrevious += RevertAllToPrevious;
            uiCtlLinkResetBtns.DoResetToStandard += ResetAllToStandard;

            Config.ConfigurationSaved += ConfigurationSavedHandler;
            UpdateDefaultStateIndicators();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            Config.ConfigurationSaved -= ConfigurationSavedHandler;
            uiCtlLinkResetBtns.DoRevertToPrevious -= RevertAllToPrevious;
            uiCtlLinkResetBtns.DoResetToStandard -= ResetAllToStandard;

            base.OnNavigatedFrom(e);
        }

        // ---- 442 vWG DSMS actions --------------------------------------------------------------------------------

        // JSON snapshot of the DSMS config taken when DSMS was opened; used by "Revert all to previous".
        private string _dsmsPrevSnapshotJson;

        // 442 vWG Battle Book munition standards, keyed by munition Name. Laser code is never touched. Values are the
        // config/UI strings: combo settings = the enum's integer index, AutoLase = "True"/"False".
        //   HOFOptions: 1200=4, 1800=6.  RPMOptions: 0=0, 1000=2.  ReleaseModes: RIP_SGL=2.
        private static readonly Dictionary<string, Action<MunitionSettings>> _vwgStandards = new()
        {
            ["GBU-54"]  = s => { s.AutoLase = "True"; s.LaseSeconds = "14"; s.ImpactAngle = "60"; },
            ["CBU-87"]  = s => { s.HOFOption = "6"; s.RPMOption = "2"; s.ReleaseMode = "2"; s.RippleQty = "2"; },
            ["CBU-103"] = s => { s.HOFOption = "6"; s.RPMOption = "2"; s.ReleaseMode = "2"; s.RippleQty = "2"; },
            ["CBU-97"]  = s => { s.HOFOption = "4"; s.RPMOption = "0"; s.ReleaseMode = "2"; s.RippleQty = "2"; },
            ["CBU-105"] = s => { s.HOFOption = "4"; s.RPMOption = "0"; s.ReleaseMode = "2"; s.RippleQty = "2"; },
        };

        /// <summary>
        /// restore all DSMS settings to the snapshot taken when DSMS was opened ("Revert all to previous").
        /// </summary>
        private void RevertAllToPrevious()
        {
            if (string.IsNullOrEmpty(_dsmsPrevSnapshotJson))
                return;
            DSMSSystem prev = JsonSerializer.Deserialize<DSMSSystem>(_dsmsPrevSnapshotJson);
            DSMSConfig.LaserCode = prev.LaserCode;
            DSMSConfig.MunitionSettingMap = prev.MunitionSettingMap;
            DSMSConfig.CustomProfileMap = prev.CustomProfileMap;
            DSMSConfig.ProfileOrder = prev.ProfileOrder;
        }

        /// <summary>
        /// apply the 442 vWG Battle Book standard to every munition that has one defined (laser code untouched).
        /// </summary>
        private void ResetAllToStandard()
        {
            foreach (A10CMunition munition in A10CMunition.GetMunitions())
                if (_vwgStandards.TryGetValue(munition.Name, out Action<MunitionSettings> apply))
                    apply(DSMSConfig.GetMunitionSettings(munition));
        }
    }
}
