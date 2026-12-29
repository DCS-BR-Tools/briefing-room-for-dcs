using BriefingRoom4DCS.Data;
using System.Text.RegularExpressions;

namespace BriefingRoom4DCS.Tests;

[Collection("Database collection")]
public class RussianLocalizationTests(DatabaseFixture fixture)
{
    [Theory]
    [InlineData("SystemDebugMode", "ОТЛАДКА", "DEBUG MENU")]
    [InlineData("CG_FATCOW", "Вертолёт FATCOW не найден", "FATCOW helicopter not found")]
    public void MissionScriptsResolveBothLanguages(string script, string russian, string english)
    {
        var path = System.IO.Path.Combine(BriefingRoom.GetBriefingRoomRootPath(), "Include", "Lua", "MissionFeatures", script + ".lua");
        var source = System.IO.File.ReadAllText(path);
        foreach (var (language, expected) in new[] { ("ru", russian), ("en", english) })
        {
            var translated = fixture.Db.Language.ReplaceValues(language, source);
            Assert.Contains(expected, translated);
            Assert.DoesNotContain("$LANG_BR", translated);
        }
    }

    [Fact]
    public void CaucasusMissionUsesRussianBriefing()
    {
        var generator = new BriefingRoom(fixture.Db) { LanguageKey = "ru" };
        var mission = generator.GenerateMission(System.IO.Path.Combine(BriefingRoom.GetBriefingRoomRootPath(), "testTemplates", "Caucasus.brt"));
        Assert.Equal("ru", mission.LangKey);
        Assert.Matches("[А-Яа-я]", mission.Briefing.Description);
    }

    [Fact]
    public void TaskNamesSwitchWithoutChangingTheEnglishDefault()
    {
        var task = fixture.Db.GetEntry<DBEntryObjectiveTask>("DestroyAll");
        Assert.Equal("Уничтожение всех целей", task.UIDisplayName.Get("ru"));
        Assert.Equal("Destroy, all", task.UIDisplayName.Get("en"));
        Assert.Equal(task.UIDisplayName.Get("en"), task.UIDisplayName.Get("unknown"));
    }

    [Fact]
    public void RussianBriefingTasksPreserveAllVariables()
    {
        static string[] Tokens(string value) =>
            Regex.Matches(value, @"\$\w+\$").Select(m => m.Value).Order().ToArray();

        var tasks = fixture.Db.GetAllEntries<DBEntryObjectiveTask>();
        Assert.NotEmpty(tasks);
        foreach (var task in tasks)
            foreach (var text in task.BriefingTask)
            {
                Assert.True(text.ContainsKey("ru"), task.ID);
                Assert.Equal(Tokens(text.Get("en")), Tokens(text.Get("ru")));
            }
    }

    [Fact]
    public void StageWarningIncludesAllArguments()
    {
        var result = fixture.Db.Language.Translate("ru", "StageRepeatedFailureCutoff", "Alpha", 2, 5, "Fault");
        foreach (var value in new[] { "Этап", "Alpha", "2", "5", "Fault" })
            Assert.Contains(value, result);
    }
}
