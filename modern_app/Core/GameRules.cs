using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace OverwatchRandomizer.Modern.Core;

public enum Role { Tank, Damage, Support }
public enum HeroPool { Standard, Stadium }
public enum RandomizerMode { FiveVsFive, SixVsSix, Open, Stadium, Custom }

public sealed record Hero(string Name, Role Role, bool Stadium)
{
    public string ImageName { get; } = $"hero_{Slug(Name)}.png";

    private static string Slug(string value)
    {
        var result = new StringBuilder();
        foreach (var character in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark &&
                char.IsLetterOrDigit(character))
                result.Append(char.ToLowerInvariant(character));
        }
        return result.ToString();
    }
}

public static class HeroCatalog
{
    // Live roster verified 2026-12-19: https://overwatch.blizzard.com/en-us/heroes/
    public static readonly IReadOnlyList<Hero> All =
    [
        new("D.Mon", Role.Tank, false),
        new("D.Va", Role.Tank, true), new("Domina", Role.Tank, false),
        new("Doomfist", Role.Tank, true), new("Hazard", Role.Tank, true),
        new("Junker Queen", Role.Tank, true), new("Mauga", Role.Tank, false),
        new("Orisa", Role.Tank, true), new("Ramattra", Role.Tank, true),
        new("Reinhardt", Role.Tank, true), new("Roadhog", Role.Tank, false),
        new("Sigma", Role.Tank, true), new("Winston", Role.Tank, true),
        new("Wrecking Ball", Role.Tank, false), new("Zarya", Role.Tank, true),

        new("Anran", Role.Damage, false), new("Ashe", Role.Damage, true),
        new("Bastion", Role.Damage, false), new("Cassidy", Role.Damage, true),
        new("Echo", Role.Damage, false), new("Emre", Role.Damage, false),
        new("Freja", Role.Damage, true), new("Genji", Role.Damage, true),
        new("Hanzo", Role.Damage, false), new("Hudson", Role.Damage, false),
        new("Junkrat", Role.Damage, true),
        new("Mei", Role.Damage, true), new("Pharah", Role.Damage, true),
        new("Reaper", Role.Damage, true), new("Shion", Role.Damage, false),
        new("Sierra", Role.Damage, false), new("Sojourn", Role.Damage, true),
        new("Soldier: 76", Role.Damage, true),
        new("Symmetra", Role.Damage, false), new("Torbjörn", Role.Damage, true),
        new("Tracer", Role.Damage, true), new("Vendetta", Role.Damage, true),
        new("Venture", Role.Damage, false), new("Widowmaker", Role.Damage, false),

        new("Ana", Role.Support, true), new("Baptiste", Role.Support, false),
        new("Brigitte", Role.Support, true), new("Doctrine", Role.Support, false),
        new("Illari", Role.Support, false),
        new("Jetpack Cat", Role.Support, true), new("Juno", Role.Support, true),
        new("Kiriko", Role.Support, true), new("Lifeweaver", Role.Support, false),
        new("Lúcio", Role.Support, true), new("Mercy", Role.Support, true),
        new("Mizuki", Role.Support, false), new("Moira", Role.Support, true),
        new("Sombra", Role.Support, false),
        new("Wuyang", Role.Support, true), new("Zenyatta", Role.Support, true),
    ];

    private static readonly Dictionary<Role, (ReadOnlyCollection<Hero> Standard, ReadOnlyCollection<Hero> Stadium)> ByRole =
        All.GroupBy(hero => hero.Role).ToDictionary(group => group.Key, group =>
            (group.ToList().AsReadOnly(), group.Where(hero => hero.Stadium).ToList().AsReadOnly()));

    public static IReadOnlyList<Hero> For(Role role, HeroPool pool)
    {
        var choices = ByRole[role];
        return pool == HeroPool.Stadium ? choices.Stadium : choices.Standard;
    }
}

public static class GameRules
{
    private static readonly Role[] DefaultRoles = [Role.Tank, Role.Damage, Role.Damage, Role.Support, Role.Support];

    public static List<Role> RandomizerRoles(RandomizerMode mode, int customCount, Random random)
    {
        var count = mode switch
        {
            RandomizerMode.FiveVsFive or RandomizerMode.Stadium => 5,
            RandomizerMode.SixVsSix or RandomizerMode.Open => 6,
            _ => Math.Clamp(customCount, 1, 10),
        };
        var roles = mode switch
        {
            RandomizerMode.FiveVsFive or RandomizerMode.Stadium => DefaultRoles.ToList(),
            RandomizerMode.SixVsSix => [Role.Tank, .. DefaultRoles],
            RandomizerMode.Open =>
            [Role.Tank, Role.Tank, Role.Damage, Role.Damage, Role.Damage, Role.Damage,
             Role.Damage, Role.Damage, Role.Support, Role.Support, Role.Support, Role.Support,
             Role.Support, Role.Support],
            _ => Enumerable.Range(0, count).Select(_ => (Role)random.Next(3)).ToList(),
        };
        Shuffle(roles, random);
        if (roles.Count > count) roles.RemoveRange(count, roles.Count - count);
        return roles;
    }

    public static List<Hero> HeroesFor(IReadOnlyList<Role> roles, HeroPool pool, Random random)
    {
        var selected = new List<Hero>(roles.Count);
        var remaining = new List<Hero>?[3];
        for (var index = 0; index < roles.Count; index++)
        {
            var role = roles[index];
            var available = remaining[(int)role] ??= HeroCatalog.For(role, pool).ToList();
            var choice = random.Next(available.Count);
            selected.Add(available[choice]);
            available.RemoveAt(choice);
        }
        return selected;
    }

    public static List<Hero> GameRoster(HeroPool pool, Random random) =>
        HeroesFor(RandomizerRoles(RandomizerMode.FiveVsFive, 5, random), pool, random);

    public static int RoundPoints(RoundStats stats) => checked((int)(
        55 + stats.Eliminations * 12L + stats.ObjectiveSeconds / 10 * 10 +
        stats.Damage / 400 + stats.Healing / 400 - stats.Deaths * 5L));

    public static int TransferReceived(int amount) => amount / 2 + amount % 2;

    public static string RoleName(Role role) => role switch
    {
        Role.Tank => "Танк",
        Role.Damage => "Урон",
        _ => "Поддержка",
    };

    private static void Shuffle<T>(IList<T> values, Random random)
    {
        for (var index = values.Count - 1; index > 0; index--)
        {
            var other = random.Next(index + 1);
            (values[index], values[other]) = (values[other], values[index]);
        }
    }
}
