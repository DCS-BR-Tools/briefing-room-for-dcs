using BriefingRoom4DCS.Data;
using BriefingRoom4DCS.Template;
using System.Text.Json;

namespace BriefingRoom4DCS.Tests;

// The hint-map JS in CommonGUI/wwwroot/js/map.js routes airbase markers and zone
// polygons into per-side Leaflet layer groups by string-matching the keys it
// receives from BriefingRoom.GetMapSupportingMapData (DrawingMaker.GetPreviewMapData).
// If those prefixes drift on the C# side, the planner toggles silently stop
// filtering. These tests lock the contract so a rename on either side trips CI.
[Collection("Database collection")]
public class MapDataContractTests
{
    DatabaseFixture fixture;

    public MapDataContractTests(DatabaseFixture fixture)
    {
        this.fixture = fixture;
    }

    static readonly string[] PlannerJsKeyPrefixes =
    {
        "Blue_AIRBASE",
        "Enemy_AIRBASE",
        "Neutral_AIRBASE",
        "PLAYER_AIRBASE",
        "BLUE",
        "RED",
    };

    [Fact]
    public void TheaterDataRetainsExistingIdentifiersAndAssociations()
    {
        var theater = fixture.Db.GetEntry<DBEntryTheater>("Caucasus");
        var airbase = fixture.Db.GetEntry<DBEntryAirbase>("CaucasusGelendzhik");
        var situation = fixture.Db.GetEntry<DBEntrySituation>("PersainGulfRebellian");

        Assert.NotNull(theater);
        Assert.Equal("Caucasus", theater.DCSID);
        Assert.NotEmpty(theater.WaterCoordinates);
        Assert.NotNull(airbase);
        Assert.Equal("caucasus", airbase.Theater);
        Assert.NotNull(situation);
        Assert.Equal("persiangulf", situation.Theater);
    }

    [Fact]
    public void TheaterSpawnPointsIncludeGeneratedAndManualDataInOrder()
    {
        var theater = fixture.Db.GetEntry<DBEntryTheater>("Caucasus");
        Assert.NotNull(theater);
        var points = theater.SpawnPoints;

        Assert.Equal(53254.98828125, points[0].Coordinates.X);
        Assert.Equal(260012.65625, points[0].Coordinates.Y);
        Assert.Equal(-88416.095811945, points[^1].Coordinates.X);
        Assert.Equal(638020.31417242, points[^1].Coordinates.Y);
    }

    [Fact]
    public void GroupedTheaterFilesMatchTheirLoadedTheater()
    {
        var root = Path.Combine(BriefingRoom.GetBriefingRoomRootPath(), "DatabaseJSON", "Theaters");
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var theater = fixture.Db.GetEntry<DBEntryTheater>(Path.GetFileName(folder));
            Assert.NotNull(theater);
            Assert.True(File.Exists(Path.Combine(folder, "Theater.ini")));
            Assert.True(File.Exists(Path.Combine(folder, "TerrainBounds.json")));
            Assert.True(File.Exists(Path.Combine(folder, "SpawnPoints.json.gz")));

            using var airbases = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "Airbases.json")));
            foreach (var airbase in airbases.RootElement.EnumerateArray())
            {
                var dcsId = airbase.GetProperty("theatre").GetString();
                Assert.Equal(theater.DCSID, dcsId);
                var type = airbase.GetProperty("typeName").GetString();
                var id = type == "H"
                    ? $"{dcsId}{type}{airbase.GetProperty("ID").GetInt32()}"
                    : $"{dcsId}{type}";
                Assert.NotNull(fixture.Db.GetEntry<DBEntryAirbase>(id));
            }

            var situations = Path.Combine(folder, "Situations");
            if (!Directory.Exists(situations))
                continue;
            foreach (var file in Directory.EnumerateFiles(situations, "*.json"))
            {
                using var data = JsonDocument.Parse(File.ReadAllText(file));
                Assert.Equal(theater.DCSID, data.RootElement.GetProperty("Theater").GetString());
                Assert.NotNull(fixture.Db.GetEntry<DBEntrySituation>(Path.GetFileNameWithoutExtension(file)));
            }
        }
    }

    [Fact]
    public void PreviewMapDataKeysHonorPlannerJsContract()
    {
        var briefingRoom = new BriefingRoom(fixture.Db);
        var template = new MissionTemplate(
            fixture.Db,
            $"{BriefingRoom.GetBriefingRoomRootPath()}\\Default.brt");

        var mapData = briefingRoom.GetMapSupportingMapData(template);

        Assert.NotEmpty(mapData);
        foreach (var key in mapData.Keys)
        {
            Assert.True(
                PlannerJsKeyPrefixes.Any(prefix => key.StartsWith(prefix)),
                $"Map data key '{key}' does not match any prefix the planner JS routes on. " +
                $"Either update CommonGUI/wwwroot/js/map.js (GetHintAirbaseSide / GetHintZoneSide) " +
                $"to handle the new prefix, or update PlannerJsKeyPrefixes here.");
        }

        Assert.Contains(mapData.Keys, k =>
            k.StartsWith("Blue_AIRBASE") ||
            k.StartsWith("Enemy_AIRBASE") ||
            k.StartsWith("Neutral_AIRBASE"));
    }
}
