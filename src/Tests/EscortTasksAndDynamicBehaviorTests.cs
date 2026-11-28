using BriefingRoom4DCS.Data;
using BriefingRoom4DCS.Generator.Mission.Objectives;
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
}

