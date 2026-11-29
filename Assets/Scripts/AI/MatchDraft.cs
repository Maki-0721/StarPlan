using System;
using System.Collections.Generic;
using System.Linq;

namespace StarPlan
{
    public sealed class MatchSeatPick
    {
        public MatchSeat Seat { get; }
        public HeroPack Hero { get; }
        public string Role { get; }
        public int Team { get; }
        public bool IsPlayer { get; }

        internal MatchSeatPick(MatchSeat seat, HeroPack hero, int team, bool isPlayer)
        {
            Seat = seat;
            Hero = hero;
            Team = team;
            IsPlayer = isPlayer;
            Role = hero.Roles.FirstOrDefault(role => seat.Roles.Contains(role, PackFiles.NameComparer)) ??
                seat.Roles.FirstOrDefault() ?? hero.Roles.FirstOrDefault();
        }
    }

    public sealed class MatchDraft
    {
        static readonly StringComparer Names = PackFiles.NameComparer;
        public IReadOnlyList<MatchSeatPick> TeamA { get; }
        public IReadOnlyList<MatchSeatPick> TeamB { get; }
        public string PlayerSeat { get; }
        public bool RepeatedHeroes { get; }

        MatchDraft(MatchSeatPick[] teamA, MatchSeatPick[] teamB, string playerSeat)
        {
            TeamA = Array.AsReadOnly(teamA);
            TeamB = Array.AsReadOnly(teamB);
            PlayerSeat = playerSeat;
            RepeatedHeroes = teamA.Select(pick => pick.Hero.Id).Distinct(Names).Count() != teamA.Length ||
                teamB.Select(pick => pick.Hero.Id).Distinct(Names).Count() != teamB.Length;
        }

        public static IReadOnlyList<string> EligibleSeats(MapPack map, HeroPack player)
        {
            var seats = map?.Match?.Seats;
            if (seats == null || player == null) return Array.Empty<string>();
            var preferred = seats.Select(seat => (Seat: seat, Rank: Preference(player, seat)))
                .Where(candidate => candidate.Rank >= 0).OrderBy(candidate => candidate.Rank)
                .Select(candidate => candidate.Seat.Id).ToArray();
            // A valid map remains playable if the selected hero fits none of its seats.
            if (preferred.Length == 0 && seats.Count > 0) return Array.AsReadOnly(new[] { seats[0].Id });
            return Array.AsReadOnly(preferred);
        }

        public static MatchDraft BuildRandom(MapPack map, IReadOnlyList<HeroPack> heroes, Random random = null)
        {
            var seats = map?.Match?.Seats;
            if (seats == null || seats.Count == 0 || heroes == null) return null;
            var candidates = heroes.Where(hero => hero != null).GroupBy(hero => hero.Id, Names)
                .Select(group => group.First()).ToArray();
            if (candidates.Length == 0) return null;
            candidates = PreferModeled(candidates, seats.Count);

            random ??= new Random();
            int player = random.Next(seats.Count);
            return new MatchDraft(Fill(0), Fill(1), seats[player].Id);

            MatchSeatPick[] Fill(int team)
            {
                var pool = (HeroPack[])candidates.Clone();
                var picks = new MatchSeatPick[seats.Count];
                for (int i = 0; i < seats.Count; i++)
                {
                    if (i < pool.Length)
                    {
                        int chosen = random.Next(i, pool.Length);
                        (pool[chosen], pool[i]) = (pool[i], pool[chosen]);
                    }
                    var hero = pool[i < pool.Length ? i : random.Next(pool.Length)];
                    picks[i] = new MatchSeatPick(seats[i], hero, team, team == 0 && i == player);
                }
                return picks;
            }
        }

        public static MatchDraft Build(MapPack map, IReadOnlyList<HeroPack> heroes, HeroPack player,
            string requestedSeat = null, Random random = null)
        {
            var seats = map?.Match?.Seats;
            if (seats == null || seats.Count == 0 || player == null) return null;
            var eligible = EligibleSeats(map, player);
            string chosen = eligible.FirstOrDefault(seat => Names.Equals(seat, requestedSeat)) ?? eligible[0];
            var candidates = (heroes ?? Array.Empty<HeroPack>()).Concat(new[] { player })
                .Where(hero => hero != null).GroupBy(hero => hero.Id, Names).Select(group => group.First()).ToArray();
            random ??= new Random();
            candidates = PreferModeled(candidates, seats.Count);
            return new MatchDraft(Fill(0, chosen, player), Fill(1, null, null), chosen);

            MatchSeatPick[] Fill(int team, string reservedId, HeroPack human)
            {
                var assigned = new HeroPack[seats.Count];
                var used = new HashSet<string>(Names);
                int reserved = -1;
                if (human != null)
                {
                    for (int i = 0; i < seats.Count; i++)
                    {
                        if (!Names.Equals(seats[i].Id, reservedId)) continue;
                        reserved = i;
                        assigned[i] = human;
                        used.Add(human.Id);
                        break;
                    }
                }

                // Match the primary roles first, then match the secondary roles among unused heroes.
                // A chain can move an earlier pick within the same preference pass to open a better fit.
                FillCompatible(seats, candidates, assigned, used, 0);
                FillCompatible(seats, candidates, assigned, used, 1);
                for (int i = 0; i < assigned.Length; i++)
                {
                    if (assigned[i] != null) continue;
                    var unused = candidates.Where(hero => !used.Contains(hero.Id)).ToArray();
                    var pool = unused.Length > 0 ? unused : candidates;
                    HeroPack next = pool[random.Next(pool.Length)];
                    assigned[i] = next;
                    used.Add(next.Id);
                }

                var result = new MatchSeatPick[assigned.Length];
                for (int i = 0; i < result.Length; i++)
                    result[i] = new MatchSeatPick(seats[i], assigned[i], team, i == reserved);
                return result;
            }
        }

        static HeroPack[] PreferModeled(HeroPack[] heroes, int seatCount)
        {
            var modeled = heroes.Where(hero => !hero.Primitive).ToArray();
            return modeled.Length >= seatCount ? modeled : heroes;
        }

        static void FillCompatible(IReadOnlyList<MatchSeat> seats, HeroPack[] candidates, HeroPack[] assigned,
            HashSet<string> used, int rank)
        {
            var phase = new Dictionary<int, HeroPack>();
            var owners = new Dictionary<string, int>(Names);
            var available = candidates.Where(hero => !used.Contains(hero.Id)).ToArray();
            for (int root = 0; root < assigned.Length; root++)
            {
                if (assigned[root] != null) continue;
                var frontier = new Queue<int>();
                var previous = new Dictionary<int, (int Seat, HeroPack Hero)>();
                var seen = new HashSet<int> { root };
                frontier.Enqueue(root);
                bool matched = false;
                while (frontier.Count > 0 && !matched)
                {
                    int seat = frontier.Dequeue();
                    foreach (var hero in available)
                    {
                        if (Preference(hero, seats[seat]) != rank) continue;
                        if (owners.TryGetValue(hero.Id, out int occupied))
                        {
                            if (seen.Add(occupied))
                            {
                                previous.Add(occupied, (seat, hero));
                                frontier.Enqueue(occupied);
                            }
                            continue;
                        }
                        AssignChain(seat, hero);
                        matched = true;
                        break;
                    }
                }

                void AssignChain(int seat, HeroPack hero)
                {
                    while (true)
                    {
                        phase[seat] = hero;
                        owners[hero.Id] = seat;
                        if (!previous.TryGetValue(seat, out var earlier)) break;
                        seat = earlier.Seat;
                        hero = earlier.Hero;
                    }
                }
            }

            foreach (var value in phase)
            {
                assigned[value.Key] = value.Value;
                used.Add(value.Value.Id);
            }
        }

        static int Preference(HeroPack hero, MatchSeat seat)
        {
            for (int i = 0; i < hero.Roles.Count; i++)
                if (seat.Roles.Contains(hero.Roles[i], Names))
                    return i;
            return -1;
        }
    }
}

