using System.Text;
using System.Text.Json;

namespace OverwatchRandomizer.Modern.Core;

public enum CounterpickMode { FiveVsFive, SixVsSix, Stadium }

public readonly record struct CounterpickPick(Hero Hero, int Score);
public sealed record CounterpickTeam(IReadOnlyList<CounterpickPick> Picks, int Score);

public sealed class CounterpickEngine
{
    private static readonly Dictionary<string, Hero> HeroesByName = HeroCatalog.All
        .ToDictionary(hero => Normalize(hero.Name));
    private readonly Dictionary<string, CounterpickPick[]> counters;
    private readonly HashSet<string> ratedHeroes;

    public CounterpickEngine(JsonElement snapshot)
    {
        counters = snapshot.GetProperty("heroes").EnumerateObject().ToDictionary(
            item => Normalize(item.Name),
            item => item.Value.GetProperty("countered_by").EnumerateArray()
                .Select(counter => (Hero: HeroesByName.GetValueOrDefault(Normalize(counter.GetProperty("hero").GetString() ?? "")), Counter: counter))
                .Where(item => item.Hero is not null)
                .Select(item => new CounterpickPick(item.Hero!,
                    item.Counter.GetProperty("strength").GetInt32())).ToArray());
        ratedHeroes = HeroCatalog.All.Where(hero => HasData(hero.Name)).Select(hero => hero.Name).ToHashSet();
    }

    public bool HasData(string name) => counters.TryGetValue(Normalize(name), out var picks) && picks.Length > 0;

    public static IReadOnlyList<string> MatchHeroes(string input) => input
        .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(name => HeroesByName.GetValueOrDefault(Normalize(name))?.Name)
        .OfType<string>().Distinct().ToArray();

    public IReadOnlyList<CounterpickTeam> Calculate(IEnumerable<string> enemies, CounterpickMode mode, int count = 5)
    {
        var scores = new Dictionary<string, int>();
        foreach (var enemy in enemies.Select(Normalize).Distinct())
        {
            if (mode == CounterpickMode.Stadium && HeroesByName.GetValueOrDefault(enemy)?.Stadium != true) continue;
            if (!counters.TryGetValue(enemy, out var picks)) continue;
            foreach (var pick in picks) scores[pick.Hero.Name] = scores.GetValueOrDefault(pick.Hero.Name) + pick.Score;
        }
        if (scores.Count == 0) return [];

        var pool = mode == CounterpickMode.Stadium ? HeroPool.Stadium : HeroPool.Standard;
        var ranked = Enum.GetValues<Role>().Select(role => (
            Slots: role == Role.Tank && mode != CounterpickMode.SixVsSix ? 1 : 2,
            Picks: HeroCatalog.For(role, pool).Where(hero => ratedHeroes.Contains(hero.Name))
                .Select(hero => new CounterpickPick(hero, scores.GetValueOrDefault(hero.Name))).ToArray())).ToArray();
        foreach (var group in ranked)
            Array.Sort(group.Picks, static (a, b) => a.Score != b.Score
                ? b.Score.CompareTo(a.Score) : string.CompareOrdinal(a.Hero.Name, b.Hero.Name));
        var teamCount = Math.Min(count, ranked.Min(group => group.Picks.Length / group.Slots));
        var teamSize = ranked.Sum(group => group.Slots);
        var result = new List<CounterpickTeam>(Math.Max(0, teamCount));
        for (var teamIndex = 0; teamIndex < teamCount; teamIndex++)
        {
            var picks = new CounterpickPick[teamSize];
            var offset = 0;
            foreach (var group in ranked)
            {
                Array.Copy(group.Picks, teamIndex * group.Slots, picks, offset, group.Slots);
                offset += group.Slots;
            }
            result.Add(new CounterpickTeam(picks, picks.Sum(pick => pick.Score)));
        }
        return result;
    }

    private static string Normalize(string value)
    {
        var result = new StringBuilder();
        foreach (var character in value.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(character)) result.Append(char.ToLowerInvariant(character));
        return result.ToString();
    }
}
