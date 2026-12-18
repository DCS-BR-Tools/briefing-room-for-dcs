using BriefingRoom4DCS.Data;
using BriefingRoom4DCS.Data.JSON;
using BriefingRoom4DCS.Generator;
using BriefingRoom4DCS.Template;
using System.Text.Json;

namespace BriefingRoom4DCS.Tests;

[Collection("Database collection")]
public class OperationalDataWarningsTests
{
    private readonly DatabaseFixture fixture;

    public OperationalDataWarningsTests(DatabaseFixture fixture)
    {
        this.fixture = fixture;
    }

    [Theory]
    [InlineData("F-16C_50", "F-16C bl.50 AI", false)]
    [InlineData("F-104G", "F-104 Assets by Aerges", false)]
    [InlineData("F-16A", null, false)]
    [InlineData("Su-25", "Su-25 AI", false)]
    [InlineData("AH-64D_BLK_II", "AH-64D BLK.II AI", false)]
    [InlineData("AA8", "TechWeaponPack", false)]
    [InlineData("ALBATROS", "Currenthill Assets Pack", false)]
    [InlineData("345 Excavator", "South_Atlantic_Assets", false)]
    [InlineData("463_Pallet", "C-130-Assets", false)]
    [InlineData("FARP_SINGLE_01", "South_Atlantic_Assets", false)]
    [InlineData(".Ammunition depot", null, false)]
    [InlineData("A-4E-C", "A-4E-C", true)]
    public void ExistingUnitsRetainModuleClassification(string id, string? module, bool isMod)
    {
        var unit = fixture.Db.GetEntry<DBEntryJSONUnit>(id);

        Assert.NotNull(unit);
        Assert.Equal(module, unit.Module);
        Assert.Equal(isMod, unit.IsMod);
        Assert.NotEmpty(unit.Families);
    }

    [Theory]
    [InlineData("F-104G", true)]
    [InlineData("Su-25", false)]
    public void NewCoreAircraftHaveExpectedPlayerAvailability(string id, bool playerControllable)
    {
        var aircraft = Assert.IsAssignableFrom<DBEntryAircraft>(fixture.Db.GetEntry<DBEntryJSONUnit>(id));
        Assert.Equal(playerControllable, aircraft.PlayerControllable);
        Assert.NotEmpty(aircraft.Operators);
    }

    [Theory]
    [InlineData("UnitCars")]
    [InlineData("UnitPlanes")]
    [InlineData("UnitHelicopters")]
    [InlineData("UnitShips")]
    [InlineData("UnitWarehouses")]
    [InlineData("UnitFortifications")]
    [InlineData("UnitCargo")]
    [InlineData("UnitHeliports")]
    public void CoreUnitsAreOrderedByIdAcrossModules(string dataset)
    {
        var corePath = Path.Combine(BriefingRoom.GetBriefingRoomRootPath(), "DatabaseJSON", "Units", "Core");
        var unitIds = new HashSet<string>(StringComparer.InvariantCulture);
        foreach (var file in Directory.EnumerateFiles(corePath, dataset + ".json", SearchOption.AllDirectories))
        {
            using var units = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var unit in units.RootElement.EnumerateArray())
                unitIds.Add(unit.GetProperty("type").GetString()!);
        }

        Assert.NotEmpty(unitIds);
        var loadedIds = fixture.Db.GetAllEntriesIDs<DBEntryJSONUnit>().Where(unitIds.Contains);
        Assert.Equal(unitIds.OrderBy(id => id, StringComparer.Ordinal), loadedIds);
    }

    [Fact]
    public void CommunityModWeaponsAreStillLoaded()
    {
        var weapon = fixture.Db.GetEntry<DBEntryWeaponByDecade>("{DFT-400gal}");

        Assert.NotNull(weapon);
        Assert.Equal(Decade.Decade1980, weapon.StartDecade);
    }

    [Fact]
    public void UnitFileDiscoveryIncludesNestedAndLegacyModules()
    {
        var root = Path.Combine(Path.GetTempPath(), $"br-unit-discovery-{Guid.NewGuid():N}");
        var unitsPath = Path.Combine(root, "Units");
        var core = Path.Combine(unitsPath, "Core", "module", "nested");
        var mod = Path.Combine(unitsPath, "Mods", "module", "nested");
        var legacy = Path.Combine(root, "LegacyMods", "module");
        Directory.CreateDirectory(core);
        Directory.CreateDirectory(mod);
        Directory.CreateDirectory(legacy);
        var coreFile = Path.Combine(core, "UnitCars.json");
        var modFile = Path.Combine(mod, "UnitCars.json");
        var legacyFile = Path.Combine(legacy, "UnitCars.json");
        try
        {
            File.WriteAllText(coreFile, "[]");
            File.WriteAllText(modFile, "[]");
            File.WriteAllText(legacyFile, "[]");

            var (coreFiles, modFiles) = Database.DiscoverUnitFiles(unitsPath, Path.Combine(root, "LegacyMods"));

            Assert.Equal(new[] { coreFile }, coreFiles);
            Assert.Equal(new[] { modFile, legacyFile }, modFiles);
        }
        finally
        {
            File.Delete(coreFile);
            File.Delete(modFile);
            File.Delete(legacyFile);
            Directory.Delete(core);
            Directory.Delete(Path.GetDirectoryName(core)!);
            Directory.Delete(Path.Combine(unitsPath, "Core"));
            Directory.Delete(mod);
            Directory.Delete(Path.GetDirectoryName(mod)!);
            Directory.Delete(Path.Combine(unitsPath, "Mods"));
            Directory.Delete(unitsPath);
            Directory.Delete(legacy);
            Directory.Delete(Path.Combine(root, "LegacyMods"));
            Directory.Delete(root);
        }
    }

    [Fact]
    public void CoreModuleFilesKeepUnitDataAndMetadataTogether()
    {
        var corePath = Path.Combine(BriefingRoom.GetBriefingRoomRootPath(), "DatabaseJSON", "Units", "Core");
        var seenIds = new HashSet<string>(StringComparer.InvariantCulture);

        foreach (var folder in Directory.EnumerateDirectories(corePath))
        foreach (var file in Directory.EnumerateFiles(folder, "Unit*.json")
                     .Where(path => !path.EndsWith("BRInfo.json", StringComparison.Ordinal)))
        {
            using var units = JsonDocument.Parse(File.ReadAllText(file));
            using var info = JsonDocument.Parse(File.ReadAllText(file.Replace(".json", "BRInfo.json")));
            var unitIds = new HashSet<string>(StringComparer.InvariantCulture);
            foreach (var unit in units.RootElement.EnumerateArray())
            {
                var id = unit.GetProperty("type").GetString()!;
                Assert.True(unitIds.Add(id), $"Duplicate unit {id} in {file}");
                Assert.True(seenIds.Add(id), $"Duplicate core unit {id}");
                var module = unit.TryGetProperty("module", out var value) && value.ValueKind != JsonValueKind.Null
                    ? value.GetString()
                    : null;
                var expectedFolder = string.IsNullOrEmpty(module)
                    ? "BaseGame"
                    : string.Concat(module.Select(c => "<>:\"/\\|?*".Contains(c) ? '_' : c)).TrimEnd('.', ' ');
                Assert.Equal(expectedFolder, Path.GetFileName(folder));
            }

            var infoIds = info.RootElement.EnumerateArray()
                .Select(entry => entry.GetProperty("type").GetString()!).ToArray();
            Assert.Equal(infoIds.Length, infoIds.Distinct(StringComparer.InvariantCulture).Count());
            Assert.True(unitIds.SetEquals(infoIds), $"Unit metadata does not match {file}");
        }
    }

    [Fact]
    public void BunkerIsOperationalForAllCountriesDuringItsServicePeriod()
    {
        var bunker = fixture.Db.GetEntry<DBEntryJSONUnit>("Bunker");
        Assert.NotNull(bunker);

        foreach (var country in Enum.GetValues<Country>())
        {
            Assert.False(GeneratorTools.IsOperational(bunker, country, (Decade)1930));
            Assert.True(GeneratorTools.IsOperational(bunker, country, Decade.Decade1940));
            Assert.True(GeneratorTools.IsOperational(bunker, country, Decade.Decade2020));
            Assert.False(GeneratorTools.IsOperational(bunker, country, (Decade)2030));
        }
    }

    [Fact]
    public void OperationalCountriesAreReadFromUnitData()
    {
        var unit = new Unit
        {
            type = "TEST_UNIT",
            Operators = new Dictionary<string, List<int>>
            {
                ["USA"] = new() { 1980, 2020 },
                ["UK"] = new() { 1990, 2010 }
            }
        };

        var operators = DBEntryJSONUnit.GetOperationalCountries(unit, new BRInfo());

        Assert.Equal((Decade.Decade1980, Decade.Decade2020), operators[Country.USA]);
        Assert.Equal((Decade.Decade1990, Decade.Decade2010), operators[Country.UK]);
    }

    [Fact]
    public void OperationalCountriesCanBeReadOnlyFromBRInfo()
    {
        var unit = new Unit { type = "TEST_UNIT" };
        var info = new BRInfo
        {
            operators = new Dictionary<string, List<int>> { ["USA"] = new() { 1980, 2020 } }
        };

        var operators = DBEntryJSONUnit.GetOperationalCountries(unit, info);

        Assert.Equal((Decade.Decade1980, Decade.Decade2020), operators[Country.USA]);
    }

    [Theory]
    [InlineData("UnitPlanes", "PlaneFighter")]
    [InlineData("UnitHelicopters", "HelicopterAttack")]
    [InlineData("UnitCars", "VehicleAPC")]
    [InlineData("UnitShips", "ShipFrigate")]
    public void UnitLoadersPreferBRInfoOperators(string dataset, string family)
    {
        var data = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            new
            {
                type = "TEST_UNIT",
                Operators = new Dictionary<string, int[]> { ["UK"] = new[] { 1950, 1990 } },
                displayName = "Test Unit",
                module = "",
                shape = "test-shape",
                category = "Vehicle",
                paintSchemes = new Dictionary<string, object>(),
                payloadPresets = Array.Empty<object>(),
                tasks = Array.Empty<object>(),
                radio = new { frequency = 251.0, modulation = 0 },
                panelRadio = Array.Empty<object>(),
                extraProps = Array.Empty<object>(),
                callsigns = new Dictionary<string, object>()
            }
        });
        var info = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            new
            {
                type = "TEST_UNIT",
                families = new[] { family },
                operators = new Dictionary<string, int[]> { ["USA"] = new[] { 1980, 2020 } }
            }
        });
        using var tempFiles = new JsonTestFiles(dataset, data, info);

        Dictionary<string, DBEntry>? entries = null;
        var messages = CaptureWarnings(() => entries = dataset switch
        {
            "UnitPlanes" or "UnitHelicopters" => DBEntryAircraft.LoadJSON(fixture.Db, tempFiles.DataFilePath, fixture.Db.Language),
            "UnitCars" => DBEntryCar.LoadJSON(tempFiles.DataFilePath, fixture.Db.Language),
            "UnitShips" => DBEntryShip.LoadJSON(tempFiles.DataFilePath, fixture.Db.Language),
            _ => throw new ArgumentOutOfRangeException(nameof(dataset))
        });

        var unit = Assert.IsAssignableFrom<DBEntryJSONUnit>(Assert.Single(entries!).Value);
        Assert.Single(unit.Operators);
        Assert.Equal((Decade.Decade1980, Decade.Decade2020), unit.Operators[Country.USA]);
        Assert.Contains(messages, x => x.Contains("TEST_UNIT", StringComparison.Ordinal)
            && x.Contains("conflicting operational data", StringComparison.Ordinal));
    }

    [Fact]
    public void EmptyBRInfoOperatorsReplaceLegacyOperators()
    {
        var unit = new Unit
        {
            type = "TEST_UNIT",
            Operators = new Dictionary<string, List<int>> { ["USA"] = new() { 1980, 2020 } }
        };
        var info = new BRInfo { operators = new Dictionary<string, List<int>>() };

        Dictionary<Country, (Decade start, Decade end)>? operators = null;
        var messages = CaptureWarnings(() => operators = DBEntryJSONUnit.GetOperationalCountries(unit, info));

        Assert.Empty(operators!);
        Assert.Contains(messages, x => x.Contains("operational data is empty", StringComparison.Ordinal));
    }

    [Fact]
    public void MatchingOperatorMapsDoNotWarnAboutConflicts()
    {
        var unit = new Unit
        {
            type = "TEST_UNIT",
            Operators = new Dictionary<string, List<int>> { ["USA"] = new() { 1980, 2020 } }
        };
        var info = new BRInfo
        {
            operators = new Dictionary<string, List<int>> { ["usa"] = new() { 1980, 2020 } }
        };

        var messages = CaptureWarnings(() => DBEntryJSONUnit.GetOperationalCountries(unit, info));

        Assert.DoesNotContain(messages, x => x.Contains("conflicting operational data", StringComparison.Ordinal));
    }

    [Fact]
    public void PlaneParsingWarnsWhenOperationalDataIsEmpty()
    {
        using var tempFiles = new JsonTestFiles(
            "UnitPlanes",
            """
            [
              {
                "type":"TEST_PLANE",
                "Operators":{},
                "countriesWorldID":[],
                "displayName":"Test Plane",
                "module":"",
                "shape":"test-plane-shape",
                "detectionRange":0,
                "threatRangeMin":0,
                "threatRange":0,
                "paintSchemes":{},
                "payloadPresets":[],
                "tasks":[],
                "fuel":1000,
                "flares":0,
                "chaff":0,
                "radio":{"frequency":251.0,"modulation":0},
                "maxAlt":10000,
                "cruiseSpeed":250,
                "panelRadio":[],
                "extraProps":[],
                "EPLRS":false,
                "ammoType":null,
                "height":1,
                "width":1,
                "length":1,
                "callsigns":{}
              }
            ]
            """,
            """
            [
              {
                "type":"TEST_PLANE",
                "families":["PlaneFighter"],
                "lowPolly":false,
                "immovable":false,
                "playerControllable":true
              }
            ]
            """);

        var messages = CaptureWarnings(() => DBEntryAircraft.LoadJSON(fixture.Db, tempFiles.DataFilePath, fixture.Db.Language));
        Assert.Contains(messages, x => x.Contains("\"TEST_PLANE\" operational data is empty.", StringComparison.Ordinal));
    }

    [Fact]
    public void HelicopterParsingWarnsWhenOperationalDataIsEmpty()
    {
        using var tempFiles = new JsonTestFiles(
            "UnitHelicopters",
            """
            [
              {
                "type":"TEST_HELICOPTER",
                "Operators":{},
                "countriesWorldID":[],
                "displayName":"Test Helicopter",
                "module":"",
                "shape":"test-helicopter-shape",
                "detectionRange":0,
                "threatRangeMin":0,
                "threatRange":0,
                "paintSchemes":{},
                "payloadPresets":[],
                "tasks":[],
                "fuel":1000,
                "flares":0,
                "chaff":0,
                "radio":{"frequency":251.0,"modulation":0},
                "maxAlt":10000,
                "cruiseSpeed":200,
                "panelRadio":[],
                "extraProps":[],
                "EPLRS":false,
                "ammoType":null,
                "height":1,
                "width":1,
                "length":1,
                "callsigns":{}
              }
            ]
            """,
            """
            [
              {
                "type":"TEST_HELICOPTER",
                "families":["HelicopterAttack"],
                "lowPolly":false,
                "immovable":false,
                "playerControllable":true
              }
            ]
            """);

        var messages = CaptureWarnings(() => DBEntryAircraft.LoadJSON(fixture.Db, tempFiles.DataFilePath, fixture.Db.Language));
        Assert.Contains(messages, x => x.Contains("\"TEST_HELICOPTER\" operational data is empty.", StringComparison.Ordinal));
    }

    [Fact]
    public void CarParsingWarnsWhenOperationalDataIsEmpty()
    {
        using var tempFiles = new JsonTestFiles(
            "UnitCars",
            """
            [
              {
                "type":"TEST_CAR",
                "Operators":{},
                "countriesWorldID":[],
                "displayName":"Test Car",
                "module":"",
                "shape":"test-car-shape",
                "category":"Vehicle",
                "detectionRange":0,
                "threatRangeMin":0,
                "threatRange":0,
                "paintSchemes":{}
              }
            ]
            """,
            """
            [
              {
                "type":"TEST_CAR",
                "families":["VehicleAPC"],
                "lowPolly":false,
                "immovable":false,
                "playerControllable":false
              }
            ]
            """);

        var messages = CaptureWarnings(() => DBEntryCar.LoadJSON(tempFiles.DataFilePath, fixture.Db.Language));
        Assert.Contains(messages, x => x.Contains("\"TEST_CAR\" operational data is empty.", StringComparison.Ordinal));
    }

    [Fact]
    public void ShipParsingWarnsWhenOperationalDataIsEmpty()
    {
        using var tempFiles = new JsonTestFiles(
            "UnitShips",
            """
            [
              {
                "type":"TEST_SHIP",
                "Operators":{},
                "countriesWorldID":[],
                "displayName":"Test Ship",
                "module":"",
                "shape":"test-ship-shape",
                "detectionRange":0,
                "threatRangeMin":0,
                "threatRange":0,
                "categories":[],
                "helicopterStorage":0,
                "planeStorage":0
              }
            ]
            """,
            """
            [
              {
                "type":"TEST_SHIP",
                "families":["ShipFrigate"],
                "lowPolly":false,
                "immovable":false,
                "playerControllable":false
              }
            ]
            """);

        var messages = CaptureWarnings(() => DBEntryShip.LoadJSON(tempFiles.DataFilePath, fixture.Db.Language));
        Assert.Contains(messages, x => x.Contains("\"TEST_SHIP\" operational data is empty.", StringComparison.Ordinal));
    }

    [Fact]
    public void DuplicateJsonEntriesWarnAndKeepTheFirstEntry()
    {
        using var tempFiles = new JsonTestFiles(
            "UnitCars",
            """
            [
              {
                "type":"DUPLICATE_CAR",
                "Operators":{},
                "countriesWorldID":[],
                "displayName":"First Car",
                "module":"",
                "shape":"first-car-shape",
                "category":"Vehicle",
                "detectionRange":0,
                "threatRangeMin":0,
                "threatRange":0,
                "paintSchemes":{}
              },
              {
                "type":"DUPLICATE_CAR",
                "Operators":{},
                "countriesWorldID":[],
                "displayName":"Second Car",
                "module":"",
                "shape":"second-car-shape",
                "category":"Vehicle",
                "detectionRange":0,
                "threatRangeMin":0,
                "threatRange":0,
                "paintSchemes":{}
              }
            ]
            """,
            """
            [
              {
                "type":"DUPLICATE_CAR",
                "families":["VehicleAPC"],
                "lowPolly":false,
                "immovable":false,
                "playerControllable":false
              }
            ]
            """);

        Dictionary<string, DBEntry>? entries = null;
        var messages = CaptureWarnings(() =>
            entries = DBEntryCar.LoadJSON(tempFiles.DataFilePath, fixture.Db.Language));

        Assert.NotNull(entries);
        Assert.Single(entries);
        Assert.Equal("first-car-shape", Assert.IsType<DBEntryCar>(entries["DUPLICATE_CAR"]).Shape);
        Assert.Contains(messages, x => x.Contains("DUPLICATE_CAR", StringComparison.Ordinal)
            && x.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DuplicateAirbaseJsonEntriesWarnAndKeepTheFirstEntry()
    {
        using var tempFiles = new JsonTestFiles(
            "TheatersAirbases",
            """
            [
              {
                "theatre":"TestTheater",
                "ID":1,
                "displayName":"First Airbase",
                "parking":[],
                "pos":{"DCS":{"x":1,"y":2,"z":3},"World":{"alt":2,"lat":0,"lon":0}},
                "runways":[],
                "typeName":"A",
                "code":"TEST",
                "airdromeData":{"runways":[],"ATC":[],"TACAN":[],"ILS":[]}
              },
              {
                "theatre":"TestTheater",
                "ID":2,
                "displayName":"Second Airbase",
                "parking":[],
                "pos":{"DCS":{"x":4,"y":5,"z":6},"World":{"alt":5,"lat":0,"lon":0}},
                "runways":[],
                "typeName":"A",
                "code":"TEST2",
                "airdromeData":{"runways":[],"ATC":[],"TACAN":[],"ILS":[]}
              }
            ]
            """,
            "[]");

        Dictionary<string, DBEntry>? entries = null;
        var messages = CaptureWarnings(() =>
            entries = DBEntryAirbase.LoadJSON(tempFiles.DataFilePath, fixture.Db.Language));

        Assert.NotNull(entries);
        Assert.Single(entries);
        Assert.Equal(1, Assert.IsType<DBEntryAirbase>(entries["TestTheaterA"]).DCSID);
        Assert.Contains(messages, x => x.Contains("TestTheaterA", StringComparison.Ordinal)
            && x.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UnitIdentifiersThatDifferOnlyByCaseAreBothLoaded()
    {
        var units = fixture.Db.GetAllEntries<DBEntryJSONUnit>();

        Assert.Contains(units, unit => unit.ID == "Container_20ft" && unit.Module == "Massun92-Assetpack");
        Assert.Contains(units, unit => unit.ID == "container_20ft" && unit.Module == "TechWeaponPack");
        Assert.Contains(units, unit => unit.ID == "Container_40ft" && unit.Module == "Massun92-Assetpack");
        Assert.Contains(units, unit => unit.ID == "container_40ft" && unit.Module == "TechWeaponPack");
    }

    private List<string> CaptureWarnings(Action action)
    {
        var messages = new List<string>();
        var briefRoom = new BriefingRoom(fixture.Db, (message, errorLevel) =>
        {
            if (errorLevel == LogMessageErrorLevel.Warning)
                messages.Add(message);
        });

        try
        {
            action();
        }
        finally
        {
            briefRoom.SetLogHandler(null);
        }

        return messages;
    }

    private sealed class JsonTestFiles : IDisposable
    {
        private readonly string directoryPath;

        public string DataFilePath { get; }

        public JsonTestFiles(string datasetName, string jsonContent, string brInfoContent)
        {
            directoryPath = Path.Combine(Path.GetTempPath(), $"br-operational-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directoryPath);

            DataFilePath = Path.Combine(directoryPath, $"{datasetName}.json");
            var brInfoPath = Path.Combine(directoryPath, $"{datasetName}BRInfo.json");

            File.WriteAllText(DataFilePath, jsonContent);
            File.WriteAllText(brInfoPath, brInfoContent);
        }

        public void Dispose()
        {
            if (Directory.Exists(directoryPath))
                Directory.Delete(directoryPath, true);
        }
    }
}
