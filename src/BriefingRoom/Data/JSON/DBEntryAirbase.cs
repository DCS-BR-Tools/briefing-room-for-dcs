/*
==========================================================================
This file is part of Briefing Room for DCS World, a mission
generator for DCS World, by @akaAgar (https://github.com/akaAgar/briefing-room-for-dcs)

Briefing Room for DCS World is free software: you can redistribute it
and/or modify it under the terms of the GNU General Public License
as published by the Free Software Foundation, either version 3 of
the License, or (at your option) any later version.

Briefing Room for DCS World is distributed in the hope that it will
be useful, but WITHOUT ANY WARRANTY; without even the implied warranty
of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with Briefing Room for DCS World. If not, see https://www.gnu.org/licenses/
==========================================================================
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BriefingRoom4DCS.Data.JSON;
using BriefingRoom4DCS.Generator;
using Newtonsoft.Json;

namespace BriefingRoom4DCS.Data
{
    internal class DBEntryAirbase : DBEntry
    {
        internal string ATC { get; private set; }

        internal Coalition Coalition { get; set; } = Coalition.Neutral;

        internal Coordinates Coordinates { get; private set; }

        internal int DCSID { get; private set; }
        internal string ICAO { get; private set; }

        internal double Elevation { get; private set; }

        internal string ILS { get; private set; }

        internal string Name { get; private set; }

        internal DBEntryAirbaseParkingSpot[] ParkingSpots { get; private set; }

        internal string Runways { get; private set; }

        internal int RunwayLengthFt { get; private set; }

        internal string TACAN { get; private set; }

        internal string Theater { get; private set; }

        protected override bool OnLoad(string iniFilePath)
        {
            throw new NotImplementedException();
        }


        internal static Dictionary<string, DBEntry> LoadJSON(string filepath, DatabaseLanguage LangDB)
        {
            var itemMap = new Dictionary<string, DBEntry>(StringComparer.InvariantCulture);
            var data = JsonConvert.DeserializeObject<List<Airbase>>(File.ReadAllText(filepath));
            foreach (var airbase in data)
            {
                var isH = airbase.typeName == "H";
                var id = isH ? $"{airbase.theatre}{airbase.typeName}{airbase.ID}" : $"{airbase.theatre}{airbase.typeName}";
                itemMap.TryAddWithDuplicateWarning(id, new DBEntryAirbase
                {
                    ID = id,
                    UIDisplayName = new LanguageString(LangDB, GetLanguageClassName(typeof(DBEntryAirbase)), id, "displayName", (isH ? $"{airbase.typeName}{airbase.ID}" : airbase.displayName)),
                    ATC = string.Join(Constants.HTML_SLASH_BREAK, airbase.airdromeData.ATC.Select(x => GeneratorTools.FormatRadioFrequency(x))),
                    Coordinates = new Coordinates(airbase.pos.DCS.x, airbase.pos.DCS.z),
                    DCSID = airbase.ID,
                    ICAO = airbase.code,
                    Elevation = airbase.pos.World.alt,
                    ILS = string.Join(Constants.HTML_SLASH_BREAK, airbase.airdromeData.ILS.Select(x => GeneratorTools.FormatRadioFrequency(x))),
                    Name = airbase.displayName,
                    Runways = string.Join(Constants.HTML_SLASH_BREAK, airbase.airdromeData.runways),
                    RunwayLengthFt = (int)(airbase.runways.Select(x => x.length).DefaultIfEmpty().Max() * Toolbox.METERS_TO_FEET),
                    TACAN = string.Join(Constants.HTML_SLASH_BREAK, airbase.airdromeData.TACAN.Select(x => $"{x}X")),
                    Theater = airbase.theatre.ToLower(),
                    ParkingSpots = airbase.stands.Count > 0 ? DBEntryAirbaseParkingSpot.LoadJSON(airbase.stands, id) : DBEntryAirbaseParkingSpot.LoadJSON(airbase.parking, id)
                }, filepath);
            }

            return itemMap;
        }

        public DBEntryAirbase() { }

        internal DBEntryAirbase(Coordinates coords)
        {
            Coordinates = coords;
            ParkingSpots = new DBEntryAirbaseParkingSpot[1];
            RunwayLengthFt = 99999999;
        }
    }
}
