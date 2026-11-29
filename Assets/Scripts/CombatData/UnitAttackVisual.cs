using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarPlan
{
    internal sealed class UnitAttackVisual
    {
        internal BattleEffect Launch { get; }
        internal BattleEffect Impact { get; }
        internal BattleVfxSpec LaunchVisual { get; }
        internal BattleVfxSpec ImpactVisual { get; }
        internal float Flight { get; }
        internal float Arc { get; }

        UnitAttackVisual(BattleEffect launch, BattleEffect impact, float flight, float arc)
        {
            Launch = launch;
            Impact = impact;
            LaunchVisual = ReadVisual(launch);
            ImpactVisual = ReadVisual(impact);
            Flight = flight;
            Arc = arc;
        }

        internal static UnitAttackVisual Read(CnsDocument document, BattleBook book)
        {
            if (document.Find("AttackVisual") == null) return null;
            var launch = Effect("launch");
            var impact = Effect("impact");
            return launch == null && impact == null ? null :
                new UnitAttackVisual(launch, impact, Number("flight"), Number("arc") * .01f);

            BattleEffect Effect(string key)
            {
                var field = document.Get("AttackVisual", key);
                if (string.IsNullOrWhiteSpace(field.Value)) return null;
                if (book.Effects.TryGetValue(field.Value, out var effect) && effect.Type == BattleEffectType.Play)
                    return effect;
                throw document.Error(field.Line, "[AttackVisual] " + key + " 须引用 type = play 的效果：" + field.Value);
            }

            float Number(string key)
            {
                var field = document.Get("AttackVisual", key);
                if (string.IsNullOrWhiteSpace(field.Value)) return 0;
                if (float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                    value >= 0 && !float.IsInfinity(value)) return value;
                throw document.Error(field.Line, "[AttackVisual] " + key + " 须为非负有限数字");
            }
        }

        static BattleVfxSpec ReadVisual(BattleEffect effect)
        {
            if (effect == null || !effect.HasVisual) return null;
            var values = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in BattleVfxSpec.Numbers)
            {
                var expression = effect.Value(key);
                if (expression != null) values[key] = expression.Evaluate(_ => 0);
            }
            return new BattleVfxSpec(effect, values, effect.VisualAssetRoot);
        }
    }
}
