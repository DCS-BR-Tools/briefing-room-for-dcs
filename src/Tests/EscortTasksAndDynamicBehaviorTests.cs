using BriefingRoom4DCS.Data;
using BriefingRoom4DCS.Generator.Mission.Objectives;
using BriefingRoom4DCS.Mission;
using BriefingRoom4DCS.Mission.DCSLuaObjects;
using BriefingRoom4DCS.Template;

namespace BriefingRoom4DCS.Tests;

[Collection("Database collection")]
public class EscortTasksAndDynamicBehaviorTests
{
    private readonly DatabaseFixture fixture;

    public EscortTasksAndDynamicBehaviorTests(DatabaseFixture fixture)
    {
        this.fixture = fixture;
    }

    [Fact]
    public void EnumerateObjectiveIndexesMatchesFlatGeneratorOrder()
    {
        var obj0 = new MissionTemplateObjectiveRecord(new MissionTemplateObjective(fixture.Db) { SubTasks = [new MissionTemplateSubTask(fixture.Db)] });
        var obj1 = new MissionTemplateObjectiveRecord(new MissionTemplateObjective(fixture.Db) { SubTasks = [new MissionTemplateSubTask(fixture.Db)] });

        var enumerated = ObjectiveUtils.EnumerateObjectiveIndexes([obj0, obj1]).ToList();

        Assert.Equal(
            [(0, 0, (MissionTemplateSubTaskRecord)obj0), (0, 1, obj0.SubTasks[0]), (1, 2, (MissionTemplateSubTaskRecord)obj1), (1, 3, obj1.SubTasks[0])],
            enumerated);
    }

    [Theory]
    [InlineData("EscortPlane", true)]
    [InlineData("EscortHelicopters", true)]
    [InlineData("EscortGroundForces", false)]
    public void DynamicEscortBehaviorLoadsFromPresetIni(string presetId, bool expected)
    {
        var preset = fixture.Db.GetEntry<DBEntryObjectivePreset>(presetId);
        Assert.NotNull(preset);
        Assert.Equal(expected, preset.DynamicEscortBehavior);
    }

    [Theory]
    [InlineData("ToFrontLineFromPlayerAirbase", "A-10C_2", "AttackObjective")]
    [InlineData("ToFrontLineFromAirbase", "A-10C_2", "AttackObjectiveFromAirbase")]
    [InlineData("ParkedOnAirBase", "A-10C_2", "AttackObjectiveFromAirbase")]
    [InlineData("ToFrontLine", "A-10C_2", "AttackObjectiveFromAir")]
    [InlineData("Patrolling", "A-10C_2", "AttackObjectiveFromAir")]
    [InlineData("ToFrontLineFromAirbase", "C-130", "InsertAtObjectiveFromAirbase")]
    [InlineData("ToFrontLineFromPlayerAirbase", "C-130", "InsertAtObjective")]
    [InlineData("ToFrontLine", "C-130", "InsertAtObjectiveFromAir")]
    public void ResolveDynamicEscortBehaviorPreservesOriginType(
        string sourceBehaviorId,
        string aircraftId,
        string expectedBehaviorId)
    {
        var sourceBehavior = fixture.Db.GetEntry<DBEntryObjectiveTargetBehavior>(sourceBehaviorId);
        var aircraft = fixture.Db.GetEntry<DBEntryJSONUnit, DBEntryAircraft>(aircraftId);
        Assert.NotNull(sourceBehavior);
        Assert.NotNull(aircraft);

        var resolved = Escort.ResolveDynamicEscortBehaviorId(sourceBehavior.Location, aircraft);

        Assert.Equal(expectedBehaviorId, resolved);
    }

    [Theory]
    [InlineData("EscortHVA")]
    [InlineData("EscortPlane")]
    [InlineData("EscortHelicopters")]
    [InlineData("EscortFerry")]
    public void AirborneEscortPresetsUseMovingDestinationBehaviors(string presetId)
    {
        var preset = fixture.Db.GetEntry<DBEntryObjectivePreset>(presetId);
        Assert.NotNull(preset);
        Assert.NotEmpty(preset.TargetsBehaviors);
        Assert.DoesNotContain("Patrolling", preset.TargetsBehaviors);
        Assert.DoesNotContain("IdleCAP", preset.TargetsBehaviors);

        foreach (var behaviorId in preset.TargetsBehaviors)
        {
            var behavior = fixture.Db.GetEntry<DBEntryObjectiveTargetBehavior>(behaviorId);
            Assert.NotNull(behavior);
            Assert.False(behavior.IsStatic);
            Assert.DoesNotContain("Escort", behavior.InvalidTasks);
            Assert.DoesNotContain(preset.Task, behavior.InvalidTasks);
        }
    }

    [Fact]
    public void TargetBehaviorsInvalidForEscortAreInvalidForAllEscortTasks()
    {
        string[] escortTaskIds = ["Escort", "EscortPlane", "EscortHelicopter", "EscortFerry", "EscortHVA"];
        foreach (DBEntryObjectiveTargetBehavior behavior in fixture.Db.GetAllEntries<DBEntryObjectiveTargetBehavior>())
        {
            if (!behavior.InvalidTasks.Contains("Escort"))
                continue;
            foreach (var taskId in escortTaskIds)
                Assert.Contains(taskId, behavior.InvalidTasks);
        }
    }

    [Fact]
    public void GetTemplateObjectiveIndexFindsRecordRegardlessOfRuntimeIndex()
    {
        var obj0 = new MissionTemplateObjectiveRecord(new MissionTemplateObjective(fixture.Db) { SubTasks = [new MissionTemplateSubTask(fixture.Db)] });
        var obj1 = new MissionTemplateObjectiveRecord(new MissionTemplateObjective(fixture.Db) { SubTasks = [new MissionTemplateSubTask(fixture.Db)] });
        List<MissionTemplateObjectiveRecord> objectives = [obj0, obj1];

        Assert.Equal(0, ObjectiveUtils.GetTemplateObjectiveIndex(objectives, obj0));
        Assert.Equal(1, ObjectiveUtils.GetTemplateObjectiveIndex(objectives, obj0.SubTasks[0]));
        Assert.Equal(2, ObjectiveUtils.GetTemplateObjectiveIndex(objectives, obj1));
        Assert.Equal(3, ObjectiveUtils.GetTemplateObjectiveIndex(objectives, obj1.SubTasks[0]));
    }

    [Fact]
    public void EscortAndEscortFerryTasksAllowPlanesAndHelicopters()
    {
        var escortTask = fixture.Db.GetEntry<DBEntryObjectiveTask>("Escort");
        var ferryTask = fixture.Db.GetEntry<DBEntryObjectiveTask>("EscortFerry");
        var ferryPreset = fixture.Db.GetEntry<DBEntryObjectivePreset>("EscortFerry");

        Assert.NotNull(escortTask);
        Assert.NotNull(ferryTask);
        Assert.NotNull(ferryPreset);

        Assert.Contains(UnitCategory.Plane, escortTask.ValidUnitCategories);
        Assert.Contains(UnitCategory.Helicopter, escortTask.ValidUnitCategories);
        Assert.Contains(UnitCategory.Plane, ferryTask.ValidUnitCategories);
        Assert.Contains(UnitCategory.Helicopter, ferryTask.ValidUnitCategories);
        Assert.Contains(UnitCategory.Plane, ferryTask.ValidPlayerUnitCategories);
        Assert.Contains(UnitCategory.Helicopter, ferryTask.ValidPlayerUnitCategories);
        Assert.Contains("PlaneAny", ferryPreset.Targets);
        Assert.Contains("HelicopterAny", ferryPreset.Targets);

        // Legacy custom .brt templates with Task=Escort and Plane/Helicopter targets must still generate cleanly.
        var legacyPlaneMission = GenerateCustomEscortMission("Escort", "PlaneAWACS", "ToFrontLine");
        Assert.NotNull(GetObjectiveTargetGroup(legacyPlaneMission));

        var legacyHeliMission = GenerateCustomEscortMission("Escort", "HelicopterTransport", "ToFrontLine");
        Assert.NotNull(GetObjectiveTargetGroup(legacyHeliMission));
    }

    [Theory]
    [InlineData("RelocateBetweenAirbases", "Mi-24V", null)]
    [InlineData("RecoverFromAirbaseToPlayerBase", "UH-60A", null)]
    [InlineData("ToFrontLineFromAirbase", "Mi-24V", "AttackObjectiveFromAirbase")]
    [InlineData("ToFrontLine", "UH-60A", "InsertAtObjectiveFromAir")]
    public void ResolveDynamicEscortBehaviorPreservesExplicitDestinations(
        string sourceBehaviorId,
        string aircraftId,
        string? expectedBehaviorId)
    {
        var sourceBehavior = fixture.Db.GetEntry<DBEntryObjectiveTargetBehavior>(sourceBehaviorId);
        var aircraft = fixture.Db.GetEntry<DBEntryJSONUnit, DBEntryAircraft>(aircraftId);
        Assert.NotNull(sourceBehavior);
        Assert.NotNull(aircraft);

        var resolved = Escort.ResolveDynamicEscortBehaviorId(sourceBehavior.Location, aircraft, sourceBehavior.Destination);

        Assert.Equal(expectedBehaviorId, resolved);
    }

    [Fact]
    public void MultiroleFighterWithAttackObjectiveGetsSupportedGroundAttackTask()
    {
        var f16 = fixture.Db.GetEntry<DBEntryJSONUnit, DBEntryAircraft>("F-16C_50");
        Assert.NotNull(f16);
        Assert.Contains(UnitFamily.PlaneFighter, f16.Families);

        var resolvedTask = Escort.ResolveGroundAttackTask(f16, Decade.Decade2000);
        Assert.True(resolvedTask is DCSTask.GroundAttack or DCSTask.CAS);
        Assert.Contains(f16.Payloads, p => p.tasks.Contains((int)resolvedTask));

        var mission = GenerateCustomEscortMission("EscortPlane", "PlaneFighter", "AttackObjectiveFromAir");
        var targetGroup = GetObjectiveTargetGroup(mission);
        Assert.Equal("Ground Attack", targetGroup.Task);

        var spawnedUnit = targetGroup.Units.First();
        var spawnedAircraft = fixture.Db.GetEntry<DBEntryJSONUnit, DBEntryAircraft>(spawnedUnit.DCSID);
        Assert.NotNull(spawnedAircraft);
        var expectedAttackTask = Escort.ResolveGroundAttackTask(spawnedAircraft, Decade.Decade2000);
        var matchingPayloads = spawnedAircraft.Payloads
            .Where(p => p.tasks != null && p.tasks.Contains((int)expectedAttackTask))
            .ToList();
        if (matchingPayloads.Count > 0)
        {
            var spawnedClsids = spawnedUnit.Pylons.Values.Select(v => v["CLSID"]?.ToString()).OrderBy(x => x).ToList();
            Assert.Contains(matchingPayloads, p =>
                p.pylons.Where(x => x != null).Select(x => x.CLSID).OrderBy(x => x).SequenceEqual(spawnedClsids));
        }
    }

    [Fact]
    public void FixedWingInsertionResolvesDestinationAirfieldWhileHelicopterKeepsCombatDrop()
    {
        foreach (var behaviorId in new[] { "InsertAtObjectiveFromAir", "InsertAtObjectiveFromAirbase" })
        {
            var planeMission = GenerateCustomEscortMission("EscortPlane", "PlaneTransport", behaviorId);
            var planeTargetGroup = GetObjectiveTargetGroup(planeMission);
            var planeFirstWp = planeTargetGroup.Waypoints.First();
            var planeLandingWp = planeTargetGroup.Waypoints.Last();

            Assert.Equal("Landing", planeLandingWp.Action);
            Assert.NotEqual(0, planeLandingWp.AirdromeId);

            var destAirbase = planeMission.AirbaseDB.FirstOrDefault(a => a.DCSID == planeLandingWp.AirdromeId);
            Assert.NotNull(destAirbase);
            Assert.Equal(Coalition.Blue, destAirbase.Coalition);
            if (planeFirstWp.AirdromeId != 0)
                Assert.NotEqual(planeFirstWp.AirdromeId, planeLandingWp.AirdromeId);
        }

        var heliMission = GenerateCustomEscortMission("EscortHelicopter", "HelicopterTransport", "InsertAtObjectiveFromAir");
        var heliTargetGroup = GetObjectiveTargetGroup(heliMission);
        var heliLastWp = heliTargetGroup.Waypoints.Last();
        Assert.Equal("Turning Point", heliLastWp.Action);
        Assert.Equal(0, heliLastWp.AirdromeId);
        Assert.Contains(heliLastWp.Tasks, t => t.Id == "Land");
    }

    private DCSMission GenerateCustomEscortMission(string taskId, string targetId, string behaviorId)
    {
        var templatePath = Path.Combine(Path.GetTempPath(), $"escort-test-{Guid.NewGuid():N}.brt");
        try
        {
            File.WriteAllText(templatePath, $"""
                [context]
                coalitionblue=USA
                coalitionred=Russia
                decade=Decade2000
                playercoalition=Blue
                theater=Caucasus

                [playerflightgroups]
                playerflightgroup000.aircrafttype=F-16C_50
                playerflightgroup000.aiwingmen=False
                playerflightgroup000.hostile=False
                playerflightgroup000.count=2
                playerflightgroup000.payload=default
                playerflightgroup000.country=CombinedJointTaskForcesBlue
                playerflightgroup000.startlocation=ParkingHot
                playerflightgroup000.livery=default
                playerflightgroup000.overrideradioband=AM
                playerflightgroup000.overridecallsignnumber=1

                [options]
                mission=DisableKneeboardImages

                [objectives]
                objective000.preset=Custom
                objective000.task={taskId}
                objective000.target={targetId}
                objective000.targetbehavior={behaviorId}
                objective000.coordinatehint=0,0
                """);

            var briefingRoom = new BriefingRoom(fixture.Db);
            return briefingRoom.GenerateMission(templatePath);
        }
        finally
        {
            if (File.Exists(templatePath))
                File.Delete(templatePath);
        }
    }

    private static DCSGroup GetObjectiveTargetGroup(DCSMission mission)
    {
        var groups = mission.UnitLuaTables.Values
            .SelectMany(byCategory => byCategory.Values)
            .SelectMany(groupList => groupList)
            .Where(g => g.Name != null && g.Name.Contains("-TGT-"))
            .ToList();
        return Assert.Single(groups);
    }
}

