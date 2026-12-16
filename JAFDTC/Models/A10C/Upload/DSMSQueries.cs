// ********************************************************************************************************************
//
// DSMSQueries.cs -- a-10c dsms query builder
//
// Copyright(C) 2024 fizzle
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

using JAFDTC.Models.DCS;
using System.Collections.Generic;
using System.Text;

namespace JAFDTC.Models.A10C.Upload
{
    internal partial class DSMSBuilder : A10CBuilderBase, IBuilder
    {
        /// <summary>
        /// Retrieves A-10 weapon loadout from the DSMS INV page.
        /// </summary>
        private class LoadoutQueryBuilder : QueryBuilderBase, IBuilder
        {
            private Dictionary<int, string> _stationMunitionMap;

            // lazy load and cache the query data
            public Dictionary<int, string> StationMunitionMap
            {
                get
                {
                    if (_stationMunitionMap == null)
                    {
                        _stationMunitionMap = new Dictionary<int, string>(11);
                        Build();
                        // 1=GBU-54;2=AGM-65D;...
                        string[] keyVals = Query().Split(';');
                        foreach (string keyVal in keyVals)
                        {
                            string[] kv = keyVal.Split("=");
                            if (kv.Length == 2)
                            {
                                string store = kv[1] == "---" ? null : kv[1];
                                _stationMunitionMap.Add(int.Parse(kv[0]), store);
                            }
                        }
                    }

                    return _stationMunitionMap;
                }
            }

            public LoadoutQueryBuilder(IAirframeDeviceManager adm, StringBuilder sb, string query, List<string> argsQuery)
                : base(adm, sb, query, argsQuery) { }

            public override void Build(Dictionary<string, object> state = null)
            {
                AirframeDevice lmfd = _aircraft.GetDevice("LMFD");
                AddActions(lmfd, new() { "LMFD_14", "LMFD_05" }, null, WAIT_BASE); // Go to DSMS INV

                // adds query from constructor
                base.Build();
            }
        }

        /// <summary>
        /// Retrieves the A-10's weapon profiles from the DSMS profile page.
        /// </summary>
        private class DSMSProfileQueryBuilder : QueryBuilderBase, IBuilder
        {
            private Dictionary<int, int> _munitionProfileIndexMap { set; get; }

            private List<string > _profiles;
            public List<string> Profiles
            {
                get 
                {
                    if (_profiles == null)
                        DoQuery();
                    return _profiles;
                }
            }

            /// <summary>
            /// In the returned dictionary, keys are munition IDs and values are the 0-based index in the jet's default profiles.
            /// </summary>
            public Dictionary<int, int> MunitionProfileIndexMap
            {
                get
                {
                    if (_munitionProfileIndexMap == null)
                        DoQuery();
                    return _munitionProfileIndexMap;
                }
            }

            // lazy load and cache the query data
            private void DoQuery()
            {
                _munitionProfileIndexMap = new Dictionary<int, int>();
                _profiles = new List<string>();
                Build();
                // 1=WPNS OFF;2=GBU-54;3=MAVERICK;...
                string[] keyVals = Query().Split(';');
                foreach (string keyVal in keyVals)
                {
                    string[] kv = keyVal.Split("=");
                    if (kv.Length == 2)
                    {
                        _profiles.Add(kv[1]);

                        A10CMunition m = A10CMunition.GetMunitionFromProfile(kv[1]);
                        if (m != null)
                            _munitionProfileIndexMap.Add(m.ID, int.Parse(kv[0]) - 1);
                    }
                }
            }


            public DSMSProfileQueryBuilder(IAirframeDeviceManager adm, StringBuilder sb, string query, List<string> argsQuery)
                : base(adm, sb, query, argsQuery) { }

            public override void Build(Dictionary<string, object> state = null)
            {
                AirframeDevice lmfd = _aircraft.GetDevice("LMFD");
                AddActions(lmfd, new() { "LMFD_14", "LMFD_01" }, null, WAIT_BASE); // Go to DSMS Profile

                // adds query from constructor
                base.Build();
            }
        }

        /// <summary>
        /// Reads the current NOSE FZ / NOSE SET / TAIL FZ / TAIL SET shown on the DSMS INV page for the
        /// station that is currently selected on that page. Used by the upload builder so it can cycle
        /// the fuze field from whatever it is actually on to the target value, rather than assuming the
        /// field starts on a fixed default.
        ///
        /// Response format (one record): "noseFz|noseSet|tailFz|tailSet", e.g. "M904|4.0|M905|4.0".
        /// Empty / absent fields come back as "---".
        ///
        /// NOTE (DCS-side dependency): the Lua function JAFDTC_A10C_Fn_QueryInvFuze() must read the four
        /// INV-page fuze values out of the LMFD indication table. The exact indication key names (or the
        /// device argument ids) for NOSE FZ / NOSE SET / TAIL FZ / TAIL SET are not yet known and must be
        /// captured from the sim; the Lua stub documents what is needed. Until that is filled in, this
        /// query returns placeholders and must not be relied on for driving the jet.
        /// </summary>
        private class FuzeInvQueryBuilder : QueryBuilderBase, IBuilder
        {
            // parsed result for the station the INV page is currently showing
            public string NoseFuze { get; private set; }
            public string NoseSet { get; private set; }
            public string TailFuze { get; private set; }
            public string TailSet { get; private set; }

            private bool _queried;

            public void Refresh()
            {
                _queried = false;
                EnsureQueried();
            }

            private void EnsureQueried()
            {
                if (_queried)
                    return;
                _queried = true;

                Build();
                string resp = Query() ?? "";
                string[] parts = resp.Split('|');
                NoseFuze = (parts.Length > 0 && parts[0] != "---") ? parts[0] : null;
                NoseSet  = (parts.Length > 1 && parts[1] != "---") ? parts[1] : null;
                TailFuze = (parts.Length > 2 && parts[2] != "---") ? parts[2] : null;
                TailSet  = (parts.Length > 3 && parts[3] != "---") ? parts[3] : null;
            }

            public FuzeInvQueryBuilder(IAirframeDeviceManager adm, StringBuilder sb, string query, List<string> argsQuery)
                : base(adm, sb, query, argsQuery) { }

            public override void Build(Dictionary<string, object> state = null)
            {
                // the INV page must already be showing the station of interest when this query fires;
                // the upload builder selects the station before refreshing.
                base.Build();
            }
        }
    }
}
