using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator SelfTestBattleMusic(SelfTestRun run, MapPack stage, HeroPack player)
        {
            var wave = stage.Match.Wave;
            run.Require(wave != null && wave.First > 3 && stage.MusicPath == null,
                "音乐自检需要设有首波兵线且使用默认配乐的地图。");
            var decks = SelfTestField<AudioSource[]>(sceneAudio, "music");
            float originalSpeed = Time.timeScale;
            try
            {
                yield return SelfTestEnterLobby(run);
                yield return SelfTestStartMatch(run, stage, player);
                var session = match;
                // 开场曲完整放完再接循环战斗曲，首波出兵不打断开场曲。
                AudioSource opening = Playing("match_opening");
                run.Require(session != null && opening && !opening.loop && ValidClip(opening) && !Playing("match"),
                    "开局只有实际加载的单次开场曲在播放。");
                int openingSamples = opening.timeSamples;
                yield return run.Wait(() => opening.timeSamples > openingSamples, "开场音轨的播放位置没有前进。");

                double openingStarted = Time.realtimeSinceStartupAsDouble;
                float openingRemaining = opening.clip.length - opening.time;
                yield return run.Wait(() => Playing("match"), "开场曲放完后未启动战斗曲。", openingRemaining + 8);
                AudioSource battle = Playing("match");
                run.Require(battle.loop && ValidClip(battle) &&
                    Time.realtimeSinceStartupAsDouble - openingStarted >= openingRemaining - .20f,
                    "开场曲完整播放后才启动循环战斗曲。");
                yield return run.Wait(() => battle.volume > 0 && battle.timeSamples > 0,
                    "循环战斗曲没有进入输出并前进。");

                yield return run.Key(SelfTestBinding(GameplayBinding.Menu));
                yield return run.Click(run.Ui("投降"));
                yield return run.Click(run.Ui("确认投降"));
                yield return run.Wait(() => matchView.IsResult, "投降未打开结算。");
                yield return run.Wait(() => decks.All(deck => !deck.isPlaying && !deck.clip),
                    "结算后对局音乐未淡出清空。", 3);
                yield return run.Click(run.Ui("回大厅"));
                yield return run.Wait(() => Playing("selection"), "回选人大厅没有播放选人音乐。", 5);
                Debug.Log("[SelfTest] 对局音乐实际播放顺序 match_opening → match → 结算静音 → selection");
            }
            finally
            {
                Time.timeScale = originalSpeed;
                if (!working)
                {
                    if (match != null) Surrender();
                    if (matchView.IsResult || matchView.IsDraft) ReturnFromMatch();
                    ReturnToMain();
                }
            }

            AudioSource Playing(string name) =>
                Array.Find(decks, deck => deck.isPlaying && deck.clip && deck.clip.name == name);

            static bool ValidClip(AudioSource source) =>
                source.clip.samples > 0 && source.clip.channels == 2 &&
                source.clip.loadState != AudioDataLoadState.Failed;
        }
    }
}
