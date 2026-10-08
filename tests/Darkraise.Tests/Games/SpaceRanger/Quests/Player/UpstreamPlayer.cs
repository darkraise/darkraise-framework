using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit.Sdk;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Upstream's test-facing <c>QMPlayer</c> (src/lib/qmplayer/index.ts) and the tests' <c>jumpTo</c>, so the
/// ported tests read like the originals. Upstream seeds each start with Math.random; the port pins one seed, so a
/// statistical test passes or fails once for it.</summary>
internal sealed class UpstreamPlayer(QuestDocument quest, string seed = "upstream-test")
{
    /// <summary>Upstream DEFAULT_RUS_PLAYER and its Russian labels and months, verbatim (test data).</summary>
    public static readonly QuestSubstitutes Rus = new(
        "Греф",
        "Греф",
        "10000",
        "Земля",
        "Солнечная",
        "Боннасис",
        "Процион",
        DateOnly.FromDateTime(DateTime.Today),
        ["Января", "Февраля", "Марта", "Апреля", "Мая", "Июня", "Июля", "Августа", "Сентября", "Октября", "Ноября", "Декабря"],
        "Я берусь за это задание",
        "Далее",
        "Вернуться на корабль"
    );

    private QuestGameState _state = QuestPlayer.Init(quest, seed);

    public static UpstreamPlayer Load(string fixture) => new(QuestFixtures.LoadQuest(fixture));

    public void Start() => _state = QuestPlayer.Init(quest, seed);

    public QuestView GetState() => QuestPlayer.View(quest, _state, Rus);

    public void PerformJump(int jumpId) => _state = QuestPlayer.Jump(quest, _state, jumpId);

    public QuestGameState GetSaving() => _state;

    public void LoadSaving(QuestGameState state) => _state = state;

    /// <summary>Upstream jumpTo: the first active choice whose text contains <paramref name="text"/>.</summary>
    public QuestView JumpTo(string text = "")
    {
        var view = GetState();
        var choice =
            view.Choices.FirstOrDefault(c => c.Text.Contains(text, StringComparison.Ordinal) && c.Active)
            ?? throw new XunitException(
                $"No jump '{text}' in [{string.Join(" | ", view.Choices.Select(c => $"{c.JumpId}:{c.Text}:{c.Active}"))}], text: {view.Text}"
            );
        PerformJump(choice.JumpId);
        return GetState();
    }
}
