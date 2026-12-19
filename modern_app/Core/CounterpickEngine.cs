using System.Text;
using System.Text.Json;

namespace OverwatchRandomizer.Modern.Core;

public enum CounterpickMode { FiveVsFive, SixVsSix, Stadium }

public sealed record CounterpickPick(Hero Hero, int Score);
public sealed record CounterpickTeam(IReadOnlyList<CounterpickPick> Picks, int Score);

public sealed class CounterpickEngine
{
    private static readonly Dictionary<string, Hero> HeroesByName = HeroCatalog.All
        .ToDictionary(hero => Normalize(hero.Name));
    private readonly Dictionary<string, CounterpickPick[]> counters;
    private readonly HashSet<Hero> ratedHeroes;

    public CounterpickEngine(string json)
    {
        using var document = JsonDocument.Parse(json);
        counters = document.RootElement.GetProperty("heroes").EnumerateObject().ToDictionary(
            item => Normalize(item.Name),
            item => item.Value.GetProperty("countered_by").EnumerateArray()
                .Select(counter => (Hero: HeroesByName.GetValueOrDefault(Normalize(counter.GetProperty("hero").GetString() ?? "")), Counter: counter))
                .Where(item => item.Hero is not null)
                .Select(item => new CounterpickPick(item.Hero!,
                    item.Counter.GetProperty("strength").GetInt32())).ToArray());
        ratedHeroes = HeroCatalog.All.Where(hero => HasData(hero.Name)).ToHashSet();
    }

    public bool HasData(string name) => counters.TryGetValue(Normalize(name), out var picks) && picks.Length > 0;

    public static IReadOnlyList<string> MatchHeroes(string input) => input
        .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(name => HeroesByName.GetValueOrDefault(Normalize(name))?.Name)
        .OfType<string>().Distinct().ToArray();

    public IReadOnlyList<CounterpickTeam> Calculate(IEnumerable<string> enemies, CounterpickMode mode, int count = 5)
    {
        var scores = new Dictionary<Hero, int>();
        foreach (var enemy in enemies.Select(Normalize).Distinct())
        {
            if (!counters.TryGetValue(enemy, out var picks)) continue;
            foreach (var pick in picks) scores[pick.Hero] = scores.GetValueOrDefault(pick.Hero) + pick.Score;
        }
        if (scores.Count == 0) return [];

        var pool = mode == CounterpickMode.Stadium ? HeroPool.Stadium : HeroPool.Standard;
        var ranked = Enum.GetValues<Role>().Select(role => (
            Slots: role == Role.Tank && mode != CounterpickMode.SixVsSix ? 1 : 2,
            Picks: HeroCatalog.For(role, pool).Where(ratedHeroes.Contains)
                .Select(hero => new CounterpickPick(hero, scores.GetValueOrDefault(hero)))
                .OrderByDescending(pick => pick.Score).ThenBy(pick => pick.Hero.Name, StringComparer.Ordinal).ToArray())).ToArray();
        var teamCount = Math.Min(count, ranked.Min(group => group.Picks.Length / group.Slots));
        var result = new List<CounterpickTeam>();
        for (var teamIndex = 0; teamIndex < teamCount; teamIndex++)
        {
            var picks = ranked.SelectMany(group => group.Picks.Skip(teamIndex * group.Slots).Take(group.Slots)).ToArray();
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
