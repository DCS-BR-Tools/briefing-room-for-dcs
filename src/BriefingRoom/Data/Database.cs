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


namespace BriefingRoom4DCS.Data
{
    public class Database : IDatabase
    {

        public DatabaseCommon Common { get; set; }
        public DatabaseLanguage Language { get; set; }
        public string DCSSaveGamePath { get; private set; } = string.Empty;

        private readonly Dictionary<Type, Dictionary<string, DBEntry>> DBEntries;
        private readonly Dictionary<Type, Tuple<string, string>[]> UnloadedEntries = new();
        private LocalAircraftFiles localAircraftFiles;

        private bool Initialized = false;
        private bool LoadingInProgress = false;

        public Database()
        {
            Language = new DatabaseLanguage();
            Common = new DatabaseCommon();
            DBEntries = new Dictionary<Type, Dictionary<string, DBEntry>>();
            getSaveGamePath();
            this.Initialize();
        }

        public void Reset()
        {
            LoadingInProgress = false;
            Initialized = false;
            UnloadedEntries.Clear();
            this.Initialize();
        }

        internal void Initialize()
        {
            if (Initialized) return;
            BriefingRoom.PrintToLog("---------------> Initializing database...", LogMessageErrorLevel.Warning);
            if (LoadingInProgress)
            {
                BriefingRoom.PrintToLog("Database loading already in progress, cancelling...", LogMessageErrorLevel.Warning);
                return;
            }
            LoadingInProgress = true;
            Language.Load();
            Common.Load(Language);
            localAircraftFiles = new LocalAircraftFiles(DCSSaveGamePath);

            string unitsPath = Path.Combine(BRPaths.DATABASEJSON, "Units");
            string corePath = Path.Combine(unitsPath, "Core");
            string legacyModsPath = Path.Combine(BRPaths.DATABASEJSON, "Mods");
            var (coreFiles, modFiles) = DiscoverUnitFiles(unitsPath, legacyModsPath);

            // Load entries into the database
            DBEntries.Clear();
            LoadEntries<DBEntryBriefingDescription>("BriefingDescriptions");
            LoadEntries<DBEntryFeatureMission>("MissionFeatures");
            LoadEntries<DBEntryOptionsMission>("OptionsMission");
            LoadEntries<DBEntryFeatureObjective>("ObjectiveFeatures");
            LoadEntries<DBEntryObjectiveTarget>("ObjectiveTargets");
            LoadEntries<DBEntryObjectiveTask>("ObjectiveTasks");
            LoadEntries<DBEntryObjectiveTargetBehavior>("ObjectiveTargetsBehaviors");
            LoadEntries<DBEntryObjectivePreset>("ObjectivePresets"); // Must be loaded after other DBEntryObjective*, as it depends on them
            PrepLoadEntries<DBEntryTheater>("LoadTheaterEntries", "Theaters");
            PrepLoadEntries<DBEntryAirbase>("LoadTheaterAirbases", "TheatersAirbases");
            PrepLoadEntries<DBEntrySituation>("LoadTheaterSituations", "Situations");
            PrepLoadEntries<DBEntryDCSMod>("LoadEntries", "DCSMods");
            LoadJSONEntries<DBEntryWeaponByDecade>("WeaponsByDate");
            LoadJSONEntries<DBEntryWeaponByDecade>("WeaponsByDate_custom");
            LoadJSONGroupedEntries<DBEntryWeaponByDecade>(modFiles, "WeaponsByDate", false);
            LoadJSONEntries<DBEntryDynamicCargo>("DynamicCargo");
            LoadJSONUnitEntries<DBEntryCar>("UnitCars", corePath, coreFiles, modFiles);
            LoadJSONUnitEntries<DBEntryAircraft>("UnitPlanes", corePath, coreFiles, modFiles);
            LoadJSONUnitEntries<DBEntryAircraft>("UnitHelicopters", corePath, coreFiles, modFiles);
            LoadJSONUnitEntries<DBEntryShip>("UnitShips", corePath, coreFiles, modFiles);
            LoadJSONUnitEntries<DBEntryStatic>("UnitWarehouses", corePath, coreFiles);
            LoadJSONUnitEntries<DBEntryStatic>("UnitFortifications", corePath, coreFiles);
            LoadJSONUnitEntries<DBEntryStatic>("UnitCargo", corePath, coreFiles, modFiles);
            LoadJSONUnitEntries<DBEntryStatic>("UnitHeliports", corePath, coreFiles);
            PrepLoadEntries<DBEntryTemplate>("LoadJSONEntries", "Templates");
            PrepLoadEntries<DBEntryTemplate>("LoadJSONEntries", "TemplatesCustom");
            PrepLoadEntries<DBEntryLayout>("LoadJSONEntries", "Layouts");
            LoadEntries<DBEntryDefaultUnitList>("DefaultUnitLists");
            LoadEntries<DBEntryCoalition>("Coalitions");
            LoadCustomUnitEntries<DBEntryCoalition>("Coalitions");
            PrepLoadEntries<DBEntryWeatherPreset>("LoadEntries", "WeatherPresets");


            // Can't start without at least one player-controllable aircraft
            if (!GetAllEntries<DBEntryJSONUnit>().Any(x => typeof(DBEntryAircraft).Equals(x.GetType()) && ((DBEntryAircraft)x).PlayerControllable))
                throw new BriefingRoomRawException("No player-controllable aircraft found.");

            Initialized = true;
            LoadingInProgress = false;
            BriefingRoom.PrintToLog("---------------> Database initialized.", LogMessageErrorLevel.Warning);
        }

        private void PrepLoadEntries<T>(string type, string subDirectory) where T : DBEntry, new()
        {

            Type dbType = typeof(T);
            if (!DBEntries.ContainsKey(dbType))
                DBEntries.TryAdd(dbType, new Dictionary<string, DBEntry>(StringComparer.InvariantCultureIgnoreCase));
            DBEntries[dbType].Clear();
            if (!UnloadedEntries.ContainsKey(dbType))
                UnloadedEntries[dbType] = Array.Empty<Tuple<string, string>>();
            UnloadedEntries[dbType] = UnloadedEntries[dbType].Append(new(subDirectory, type)).ToArray();
        }

        private void CheckAndLoadEntries<T>() where T : DBEntry, new()
        {
            Type dbType = typeof(T);
            if (!UnloadedEntries.ContainsKey(dbType)) return;

            var entries = UnloadedEntries[dbType];
            UnloadedEntries.Remove(dbType);

            foreach (var entry in entries)
            {
                string subDirectory = entry.Item1;
                string type = entry.Item2;
                switch (type)
                {
                    case "LoadEntries":
                        LoadEntries<T>(subDirectory);
                        break;
                    case "LoadJSONEntries":
                        LoadJSONEntries<T>(subDirectory);
                        break;
                    case "LoadJSONFolderEntries":
                        LoadJSONFolderEntries<T>(subDirectory);
                        break;
                    case "LoadTheaterEntries":
                        LoadTheaterEntries<T>();
                        break;
                    case "LoadTheaterAirbases":
                        LoadTheaterAirbases<T>();
                        break;
                    case "LoadTheaterSituations":
                        LoadTheaterSituations<T>();
                        break;
                    case "LoadCustomUnitEntries":
                        LoadCustomUnitEntries<T>(subDirectory);
                        break;
                    default:
                        throw new BriefingRoomRawException($"Unknown database type {type}");
                }
            }
        }

        private void LoadEntries<T>(string subDirectory, string pattern = "*.ini", bool idFromDirectory = false, bool append = false) where T : DBEntry, new()
        {
            BriefingRoom.PrintToLog($"Loading {subDirectory.ToLower()}...");

            string directory = Path.Combine(BRPaths.DATABASE, subDirectory);
            if (!Directory.Exists(directory))
                throw new Exception($"Directory {directory} not found.");

            Type dbType = typeof(T);
            string shortTypeName = dbType.Name[7..].ToLower();

            if (!DBEntries.ContainsKey(dbType))
                DBEntries.TryAdd(dbType, new Dictionary<string, DBEntry>(StringComparer.InvariantCultureIgnoreCase));

            if (!append)
                DBEntries[dbType].Clear();

            foreach (string filePath in Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories))
            {
                string id = (idFromDirectory ? Path.GetFileName(Path.GetDirectoryName(filePath)) : Path.GetFileNameWithoutExtension(filePath))
                    .Replace(",", "").Trim(); // No commas in file names, so we don't break comma-separated arrays

                if (DBEntries[dbType].ContainsKey(id)) continue;
                T entry = new();
                if (!entry.Load(this, id, filePath)) continue;
                DBEntries[dbType].TryAdd(id, entry);
                BriefingRoom.PrintToLog($"Loaded {shortTypeName} \"{id}\"");
            }
            BriefingRoom.PrintToLog($"Found {DBEntries[dbType].Count} database entries of type \"{typeof(T).Name}\"");

            bool mustHaveAtLeastOneEntry = true;
            if ((dbType == typeof(DBEntryFeatureMission)) ||
                (dbType == typeof(DBEntryFeatureObjective)))
                mustHaveAtLeastOneEntry = false;

            // If a required database type has no entries, raise an error.
            if ((DBEntries[dbType].Count == 0) && mustHaveAtLeastOneEntry)
                throw new BriefingRoomRawException($"No valid database entries found in the \"{subDirectory}\" directory");
        }

        private void LoadJSONEntries<T>(string subDirectory, bool unitType = false, bool ignoreExisting = false) where T : DBEntry, new()
        {
            BriefingRoom.PrintToLog($"Loading {subDirectory.Replace(BRPaths.DATABASEJSON, "").ToLower()}...");

            string filePath = Path.Combine(BRPaths.DATABASEJSON, subDirectory + (Path.HasExtension(subDirectory) ? "" : ".json"));
            if (!File.Exists(filePath))
                throw new Exception($"File {filePath} not found.");

            Type dbType = typeof(T);
            if (unitType)
                dbType = typeof(DBEntryJSONUnit);


            if (!DBEntries.ContainsKey(dbType))
                DBEntries.TryAdd(dbType, new Dictionary<string, DBEntry>(
                    unitType ? StringComparer.InvariantCulture : StringComparer.InvariantCultureIgnoreCase));
            Dictionary<string, DBEntry> loadedEntries = new T() switch
            {
                DBEntryAirbase a => DBEntryAirbase.LoadJSON(filePath, Language),
                DBEntryCar a => DBEntryCar.LoadJSON(filePath, Language),
                DBEntryAircraft a => DBEntryAircraft.LoadJSON(this, filePath, Language, localAircraftFiles),
                DBEntryShip a => DBEntryShip.LoadJSON(filePath, Language),
                DBEntryStatic a => DBEntryStatic.LoadJSON(filePath, Language),
                DBEntryCargo a => DBEntryCargo.LoadJSON(filePath, Language),
                DBEntryTemplate a => DBEntryTemplate.LoadJSON(this, filePath, Language),
                DBEntryLayout a => DBEntryLayout.LoadJSON(filePath, Language),
                DBEntrySituation a => DBEntrySituation.LoadJSON(filePath, Language),
                DBEntryWeaponByDecade a => DBEntryWeaponByDecade.LoadJSON(filePath, Language),
                DBEntryDynamicCargo a => DBEntryDynamicCargo.LoadJSON(filePath, Language),
                _ => throw new BriefingRoomRawException($"JSON type {dbType} not implemented."),
            };
            foreach (var entry in loadedEntries)
            {
                if (ignoreExisting && DBEntries[dbType].ContainsKey(entry.Key))
                    continue;
                DBEntries[dbType].TryAddWithDuplicateWarning(entry.Key, entry.Value, filePath);
            }
            BriefingRoom.PrintToLog($"Found {DBEntries[dbType].Count} database entries of type \"{typeof(T).Name}\"");


            bool mustHaveAtLeastOneEntry = true;
            if ((dbType == typeof(DBEntryFeatureMission)) ||
                (dbType == typeof(DBEntryFeatureObjective)))
                mustHaveAtLeastOneEntry = false;

            // If a required database type has no entries, raise an error.
            if ((DBEntries[dbType].Count == 0) && mustHaveAtLeastOneEntry)
                throw new BriefingRoomRawException($"No valid database entries found in the \"{subDirectory}\" directory");
        }

        private void LoadJSONFolderEntries<T>(string subDirectory) where T : DBEntry, new()
        {
            BriefingRoom.PrintToLog($"Loading {subDirectory.ToLower()}...");

            string folderPath = Path.Combine(BRPaths.DATABASEJSON, subDirectory);
            if (!Directory.Exists(folderPath))
                throw new Exception($"Folder {folderPath} not found.");

            foreach (var filePath in Directory.GetFiles(folderPath))
            {
                LoadJSONEntries<T>(filePath);
            }
        }

        private void LoadTheaterEntries<T>() where T : DBEntry, new()
        {
            string theaterPath = Path.Combine(BRPaths.DATABASEJSON, "Theaters");
            string legacyPath = Path.Combine(BRPaths.DATABASE, "Theaters");
            if (!Directory.Exists(theaterPath))
            {
                LoadEntries<T>("Theaters");
                return;
            }

            LoadEntries<T>(theaterPath, "Theater.ini", idFromDirectory: true);
            if (Directory.Exists(legacyPath))
            {
                BriefingRoom.PrintToLog($"Loading additional legacy theater definitions from {legacyPath}; grouped definitions take precedence.", LogMessageErrorLevel.Warning);
                LoadEntries<T>(legacyPath, append: true);
            }
        }

        private void LoadTheaterAirbases<T>() where T : DBEntry, new()
        {
            string theaterPath = Path.Combine(BRPaths.DATABASEJSON, "Theaters");
            string legacyPath = Path.Combine(BRPaths.DATABASEJSON, "TheatersAirbases.json");
            if (!Directory.Exists(theaterPath))
            {
                LoadJSONEntries<T>("TheatersAirbases");
                return;
            }

            var folders = Directory.GetDirectories(theaterPath).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            if (folders.Length == 0)
                throw new BriefingRoomRawException($"No theater folders found in {theaterPath}.");
            foreach (var folder in folders)
                LoadJSONEntries<T>(Path.Combine(folder, "Airbases.json"));

            if (File.Exists(legacyPath))
            {
                BriefingRoom.PrintToLog($"Loading additional legacy airbases from {legacyPath}; grouped entries take precedence.", LogMessageErrorLevel.Warning);
                LoadJSONEntries<T>(legacyPath, ignoreExisting: true);
            }
        }

        private void LoadTheaterSituations<T>() where T : DBEntry, new()
        {
            string theaterPath = Path.Combine(BRPaths.DATABASEJSON, "Theaters");
            string legacyPath = Path.Combine(BRPaths.DATABASEJSON, "Situations");
            if (!Directory.Exists(theaterPath))
            {
                LoadJSONFolderEntries<T>("Situations");
                return;
            }

            var groupedFiles = Directory.GetDirectories(theaterPath)
                .Select(folder => Path.Combine(folder, "Situations"))
                .Where(Directory.Exists)
                .SelectMany(folder => Directory.GetFiles(folder, "*.json"));
            var legacyFiles = Directory.Exists(legacyPath)
                ? Directory.GetFiles(legacyPath, "*.json")
                : Array.Empty<string>();
            if (legacyFiles.Length > 0)
                BriefingRoom.PrintToLog($"Loading additional legacy situations from {legacyPath}; grouped entries take precedence.", LogMessageErrorLevel.Warning);

            var files = groupedFiles.Select(path => (path, legacy: false))
                .Concat(legacyFiles.Select(path => (path, legacy: true)))
                .OrderBy(file => Path.GetFileName(file.path), StringComparer.OrdinalIgnoreCase)
                .ThenBy(file => file.legacy)
                .ToArray();
            if (files.Length == 0)
                throw new BriefingRoomRawException($"No situations found in {theaterPath} or {legacyPath}.");
            foreach (var file in files)
                LoadJSONEntries<T>(file.path, ignoreExisting: file.legacy);
        }

        internal static (string[] coreFiles, string[] modFiles) DiscoverUnitFiles(string unitsPath, string legacyModsPath)
        {
            string corePath = Path.Combine(unitsPath, "Core");
            string modsPath = Path.Combine(unitsPath, "Mods");
            if (!Directory.Exists(modsPath) && !Directory.Exists(legacyModsPath))
                throw new BriefingRoomRawException($"No mod data folder found at {modsPath} or {legacyModsPath}.");

            var files = Directory.Exists(unitsPath)
                ? Directory.GetFiles(unitsPath, "*.json", SearchOption.AllDirectories)
                : Array.Empty<string>();
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var coreFiles = Directory.Exists(corePath)
                ? files.Where(path => path.StartsWith(corePath + Path.DirectorySeparatorChar, comparison))
                    .OrderBy(path => path, StringComparer.Ordinal).ToArray()
                : null;
            var modFiles = files.Where(path => path.StartsWith(modsPath + Path.DirectorySeparatorChar, comparison))
                .Concat(Directory.Exists(legacyModsPath)
                    ? Directory.GetFiles(legacyModsPath, "*.json", SearchOption.AllDirectories)
                    : Array.Empty<string>())
                .ToArray();
            if (Directory.Exists(modsPath) && Directory.Exists(legacyModsPath))
                BriefingRoom.PrintToLog($"Loading legacy mod data from {legacyModsPath} after {modsPath}.", LogMessageErrorLevel.Warning);
            return (coreFiles, modFiles);
        }

        private void LoadJSONUnitEntries<T>(string dataset, string corePath, string[] coreFiles, string[] modFiles = null) where T : DBEntry, new()
        {
            if (coreFiles == null)
            {
                LoadJSONEntries<T>(dataset, true);
            }
            else
            {
                if (File.Exists(Path.Combine(BRPaths.DATABASEJSON, dataset + ".json")))
                    BriefingRoom.PrintToLog($"Ignoring legacy {dataset}.json because core module data is present.", LogMessageErrorLevel.Warning);

                Type dbType = typeof(DBEntryJSONUnit);
                var existingIds = DBEntries.TryGetValue(dbType, out var existing)
                    ? existing.Keys.ToArray()
                    : Array.Empty<string>();
                if (LoadJSONGroupedEntries<T>(coreFiles, dataset, true) == 0)
                    throw new BriefingRoomRawException($"No core unit files found for {dataset} in {corePath}.");

                var loaded = DBEntries[dbType];
                var reordered = new Dictionary<string, DBEntry>(loaded.Comparer);
                foreach (var id in existingIds.Concat(loaded.Keys.OrderBy(id => id, StringComparer.Ordinal)))
                    if (loaded.TryGetValue(id, out var entry))
                        reordered.TryAdd(id, entry);
                DBEntries[dbType] = reordered;
            }

            if (modFiles != null)
                LoadJSONGroupedEntries<T>(modFiles, dataset, true);
        }

        private int LoadJSONGroupedEntries<T>(string[] files, string dataset, bool unitType) where T : DBEntry, new()
        {
            int count = 0;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (var filePath in files)
            {
                if (!string.Equals(Path.GetFileName(filePath), dataset + ".json", comparison))
                    continue;

                LoadJSONEntries<T>(filePath, unitType);
                count++;
            }
            return count;
        }

        private void LoadCustomUnitEntries<T>(string subDirectory) where T : DBEntry, new()
        {
            BriefingRoom.PrintToLog($"Custom Loading {subDirectory.ToLower()}...");

            string directory = Path.Combine(BRPaths.CUSTOMDATABASE, subDirectory);
            if (!Directory.Exists(directory))
                return;

            Type dbType = typeof(T);
            string shortTypeName = dbType.Name[7..].ToLower();

            foreach (string filePath in Directory.EnumerateFiles(directory, "*.ini", SearchOption.AllDirectories))
            {
                string id = Path.GetFileNameWithoutExtension(filePath).Replace(",", "").Trim(); // No commas in file names, so we don't break comma-separated arrays

                var entry = new T();
                if (!entry.Load(this, id, filePath)) continue;
                if (DBEntries[dbType].ContainsKey(id))
                {
                    GetEntry<T>(id).Merge(entry);
                    BriefingRoom.PrintToLog($"Updated {shortTypeName} \"{id}\"");

                }
                else
                {
                    DBEntries[dbType].TryAdd(id, entry);
                    BriefingRoom.PrintToLog($"Loaded {shortTypeName} \"{id}\"");
                }
            }
            BriefingRoom.PrintToLog($"Found {DBEntries[dbType].Count} custom database entries of type \"{typeof(T).Name}\"");

            bool mustHaveAtLeastOneEntry = true;
            if ((dbType == typeof(DBEntryFeatureMission)) ||
                (dbType == typeof(DBEntryFeatureObjective)))
                mustHaveAtLeastOneEntry = false;

            // If a required database type has no entries, raise an error.
            if ((DBEntries[dbType].Count == 0) && mustHaveAtLeastOneEntry)
                throw new BriefingRoomRawException($"No valid database entries found in the \"{subDirectory}\" directory");
        }


        public string CheckID<T>(string id, string defaultID = null, bool allowEmptyStr = false, List<string> allowedValues = null) where T : DBEntry, new()
        {

            if (string.IsNullOrEmpty(id) && allowEmptyStr) return "";
            if (allowedValues != null && allowedValues.Contains(id)) return id;
            CheckAndLoadEntries<T>();
            if (EntryExists<T>(id)) return id;
            if (!string.IsNullOrEmpty(defaultID) && EntryExists<T>(defaultID)) return CheckID<T>(defaultID);
            if (allowEmptyStr || GetAllEntriesIDs<T>().Length == 0) return "";
            return GetAllEntriesIDs<T>()[0];
        }

        public string[] CheckIDs<T>(params string[] ids) where T : DBEntry, new()
        {
            return ids.Intersect(GetAllEntriesIDs<T>(), StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();
        }

        public bool EntryExists<T>(string id) where T : DBEntry, new()
        {
            CheckAndLoadEntries<T>();
            return DBEntries[typeof(T)].ContainsKey(id ?? "");
        }

        public T[] GetAllEntries<T>() where T : DBEntry, new()
        {
            CheckAndLoadEntries<T>();
            return (from entry in DBEntries[typeof(T)].Values select (T)entry).ToArray();
        }

        public ST[] GetAllEntries<T, ST>()
            where T : DBEntry, new()
            where ST : DBEntry
        {
            CheckAndLoadEntries<T>();
            return (from entry in DBEntries[typeof(T)].Values where typeof(ST).Equals(entry.GetType()) select (ST)entry).ToArray();
        }

        public string[] GetAllEntriesIDs<T>() where T : DBEntry, new()
        {
            CheckAndLoadEntries<T>();
            if (!DBEntries.ContainsKey(typeof(T))) return null;
            return DBEntries[typeof(T)].Keys.ToArray();
        }

        public T GetEntry<T>(string id) where T : DBEntry, new()
        {
            CheckAndLoadEntries<T>();
            id ??= "";
            if (!DBEntries[typeof(T)].ContainsKey(id)) return null;
            return (T)DBEntries[typeof(T)][id];
        }

        public ST GetEntry<T, ST>(string id)
            where T : DBEntry, new()
            where ST : DBEntry
        {
            CheckAndLoadEntries<T>();
            id ??= "";
            if (!DBEntries[typeof(T)].ContainsKey(id)) return null;
            return (ST)DBEntries[typeof(T)][id];
        }

        public T[] GetEntries<T>(params string[] ids) where T : DBEntry, new()
        {
            CheckAndLoadEntries<T>();
            return (from T entry in GetAllEntries<T>() where ids.Distinct().OrderBy(x => x).Contains(entry.ID) select entry).ToArray();
        }

        public List<T> GetEntries<T>(List<string> ids) where T : DBEntry, new()
        {
            CheckAndLoadEntries<T>();
            return (from T entry in GetAllEntries<T>() where ids.Distinct().OrderBy(x => x).Contains(entry.ID) select entry).ToList();
        }


        private void getSaveGamePath()
        {
            if (!string.IsNullOrEmpty(DCSSaveGamePath))
                return;
            var userPath = Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            if (Directory.Exists(Path.Join(userPath, "Saved Games", "DCS.openbeta")))
            {
                DCSSaveGamePath = Path.Join(userPath, "Saved Games", "DCS.openbeta");
                return;
            }
            if (Directory.Exists(Path.Join(userPath, "Saved Games", "DCS")))
            {
                DCSSaveGamePath = Path.Join(userPath, "Saved Games", "DCS");
                return;
            }
        }

        public bool SetDCSSaveGamePath(string path)
        {
            if(path == DCSSaveGamePath) return true;
            if (
                Directory.Exists(path) &&
                Directory.Exists(Path.Join(path, "MissionEditor", "UnitPayloads")) &&
                Directory.Exists(Path.Join(path, "Liveries")))
            {
                DCSSaveGamePath = path;

                Reset();
                return true;
            }
            return false;
        }
    }
}
