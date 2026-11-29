using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    public sealed class MatchMapData
    {
        public MatchRulesData Rules { get; internal set; }
        public IReadOnlyList<MatchSeat> Seats { get; internal set; }
        public IReadOnlyList<MatchLane> Lanes { get; internal set; }
        public MatchWave Wave { get; internal set; }
        public IReadOnlyList<MatchBrush> Brushes { get; internal set; } = Array.Empty<MatchBrush>();
        public IReadOnlyList<MatchTower> Towers { get; internal set; }
        public IReadOnlyList<MatchCamp> Camps { get; internal set; }
        public IReadOnlyDictionary<string, MatchUnit> Units { get; internal set; }
        public string CrystalUnit { get; internal set; }
        public string TeamACrystalUnit { get; internal set; }
        public string TeamBCrystalUnit { get; internal set; }
    }

    /// <summary>One brush patch, specified by rectangles in centimetres on the map's XZ plane.</summary>
    public sealed class MatchBrush
    {
        public string Id { get; internal set; }
        public IReadOnlyList<Rect> Rectangles { get; internal set; }
        internal Rect Bounds { get; set; }
    }

    public sealed class MatchRulesData
    {
        public float StartGold { get; internal set; }
        public float GoldPerSecond { get; internal set; }
        public int MaxLevel { get; internal set; }
        // Index zero is total experience required for level 2.
        public IReadOnlyList<float> ExpTable { get; internal set; }
        public float HeroKillGold { get; internal set; }
        public float HeroKillExp { get; internal set; }
        public float HeroSight { get; internal set; }
        public float AssistWindow { get; internal set; }
        public float LaneExperienceRange { get; internal set; }
        public float FountainHealPercent { get; internal set; }
        public float FountainManaPercent { get; internal set; }
        public float FountainHealPerSecond { get; internal set; }
        public float FountainManaPerSecond { get; internal set; }
        public float FountainRadiusA { get; internal set; }
        public float FountainRadiusB { get; internal set; }
        public float TimedExp { get; internal set; }
        public float TimedExpInterval { get; internal set; }
        public IReadOnlyList<float> LaneExpShare { get; internal set; }
        public BattleExpression Respawn { get; internal set; }
    }

    public sealed class MatchSeat
    {
        public string Id { get; internal set; }
        public IReadOnlyList<string> Roles { get; internal set; }
        public string Route { get; internal set; }
        public Vector3? TeamASpawn { get; internal set; }
        public Vector3? TeamBSpawn { get; internal set; }
    }

    public sealed class MatchLane
    {
        public string Id { get; internal set; }
        public IReadOnlyList<Vector3> Path { get; internal set; }
    }

    public sealed class MatchWave
    {
        public IReadOnlyList<string> Lanes { get; internal set; }
        public IReadOnlyList<string> Units { get; internal set; }
        public float First { get; internal set; }
        public float Interval { get; internal set; }
        public float SpawnDistance { get; internal set; }
        public float Spacing { get; internal set; }
        public IReadOnlyList<MatchWaveVariant> Variants { get; internal set; }
    }

    public sealed class MatchWaveVariant
    {
        public int Every { get; internal set; }
        public BattleExpression When { get; internal set; }
        public IReadOnlyList<string> TeamAUnits { get; internal set; }
        public IReadOnlyList<string> TeamBUnits { get; internal set; }
        public bool EnemyStructureDestroyed { get; internal set; }
    }

    public sealed class MatchTower
    {
        public string Id { get; internal set; }
        public string Unit { get; internal set; }
        public int Team { get; internal set; }
        public Vector3 Position { get; internal set; }
        public float Yaw { get; internal set; }
        public bool GuardsCrystal { get; internal set; }
        public bool WaveDefense { get; internal set; }
        public string Lane { get; internal set; }
        public float VisualWidth { get; internal set; }
    }

    public sealed class MatchCamp
    {
        public string Id { get; internal set; }
        public Vector3 Position { get; internal set; }
        public float FirstSpawn { get; internal set; }
        public float Respawn { get; internal set; }
        public IReadOnlyList<MatchCampMember> Members { get; internal set; }
    }

    public sealed class MatchCampMember
    {
        public string Unit { get; internal set; }
        public Vector3 Position { get; internal set; }
        public float Yaw { get; internal set; }
    }

    public enum MatchUnitKind { Tower, Minion, Monster, Crystal }
    public enum MatchUnitMode { Passive, Aggressive }
    public enum MatchUnitTarget { Nearest, LowestHealth, Attacker }
    internal enum UnitTeamGlowMode { Off, Emission, Pale }

    public sealed class MatchUnit
    {
        public string Id { get; internal set; }
        public string Name { get; internal set; }
        public MatchUnitKind Kind { get; internal set; }
        public BattleBook Battle { get; internal set; }
        public string ModelPath { get; internal set; }
        public IReadOnlyDictionary<string, string> Animations { get; internal set; }
        public float ModelScale { get; internal set; }
        internal bool HasModelScaleOverride { get; set; }
        internal UnitTeamGlowMode TeamGlow { get; set; }
        internal UnitModelMotion ModelMotion { get; set; }
        internal UnitAttackVisual AttackVisual { get; set; }
        public float ModelYaw { get; internal set; }
        public float WaveAdvance { get; internal set; }
        public float Sight { get; internal set; }
        public float AttackRange { get; internal set; }
        public float Leash { get; internal set; }
        public MatchUnitMode Mode { get; internal set; }
        public MatchUnitTarget Target { get; internal set; }
        public bool HelpCamp { get; internal set; }
        public bool ReturnHeal { get; internal set; }
        public float Gold { get; internal set; }
        public float Exp { get; internal set; }
        public float GoldGrowth { get; internal set; }
        public float GoldCap { get; internal set; }
        public float TeamGold { get; internal set; }
        public float TeamExp { get; internal set; }
        public float TeamGoldGrowth { get; internal set; }
        public float TeamGoldCap { get; internal set; }
        public IReadOnlyDictionary<string, float> GrowthCaps { get; internal set; }
        public IReadOnlyList<string> TeamEffects { get; internal set; } = Array.Empty<string>();
        public string TeamEffect => TeamEffects.Count == 0 ? null : TeamEffects[0];
        public string KillerEffect { get; internal set; }
        public IReadOnlyList<MatchUnitSkill> Skills { get; internal set; } = Array.Empty<MatchUnitSkill>();
    }

    internal readonly struct UnitModelMotion
    {
        internal readonly float Bob, Period, Sway, RunLean, AttackLean, AttackCrouch, AttackLunge;
        internal bool Enabled => Bob != 0 || Sway != 0 || RunLean != 0 || AttackLean != 0 || AttackCrouch != 0 || AttackLunge != 0;

        internal UnitModelMotion(float bob, float period, float sway, float runLean, float attackLean,
            float attackCrouch, float attackLunge)
        {
            Bob = bob;
            Period = period;
            Sway = sway;
            RunLean = runLean;
            AttackLean = attackLean;
            AttackCrouch = attackCrouch;
            AttackLunge = attackLunge;
        }
    }

    public sealed class MatchUnitSkill
    {
        public string Id { get; internal set; }
        public BattleSkill Skill { get; internal set; }
        public BattleExpression Trigger { get; internal set; }
        public float? Damage { get; internal set; }
    }
}
