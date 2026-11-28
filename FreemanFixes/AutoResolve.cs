using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace FreemanFixes
{
    // Auto Resolve: finish a battle that's under way without fighting it. The game can already settle a fight by
    // numbers: the encounter screen's quick battle (UIEncounter.AI_CalculateAutoCombat) repeats Army.
    // AI_CalculateAutoCombat rounds until one side has nobody able to fight, and after you fall in battle the result
    // screen's "engage without you" (UIResult.ButtonEngageWithoutYou) runs one round on your army and allies against
    // the enemy. A button in the battle map's top-right corner (UIStrategy, the M map, where the cursor is free) does
    // the same rounds
    // mid-battle until a side is wiped out, then opens the game's own result: CheckCombatResult for a win (as
    // UIResult.AutoBattle does after a quick battle, with passTime past its 5 s guard), or for a loss the lost
    // siege/defence/skirmish screen PlayerDie would pick for this battle type. You sit it out as in
    // "engage without you": your own character isn't in the rounds, so you can't be killed by them.
    internal static class AutoResolve
    {
        private const int MaxRounds = 2000; // safety stop; a round always removes someone unless every shot misses
        private const float Margin = 24f;   // from the screen's top-right corner
        private const string Label = "Auto Resolve";

        private static Button button;

        // UIStrategy.Update postfix: build once, then show only while a battle is being fought.
        internal static void Opened(UIStrategy ui)
        {
            if (button == null && ui.btnDeploy != null && ui.btnDeploy.GetComponent<Button>() != null)
            {
                Build(ui);
            }
            if (button != null && button.gameObject.activeSelf != InBattle())
            {
                button.gameObject.SetActive(!button.gameObject.activeSelf);
            }
        }

        private static void Build(UIStrategy ui)
        {
            // A copy of the Deploy button, but on the map screen itself (appended last), clear of the commands panel.
            GameObject go = Object.Instantiate(ui.btnDeploy, ui.transform, false);
            go.name = "FreemanSlop_AutoResolve";
            button = go.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.interactable = true;
            foreach (Component c in go.GetComponentsInChildren<Component>(true))
            {
                if (c != null && c.GetType().Name == "LocalizationText")
                {
                    Object.DestroyImmediate(c);
                }
            }
            Text t = go.GetComponentInChildren<Text>(true);
            if (t != null)
            {
                t.text = Label;
            }
            LayoutElement le = go.GetComponent<LayoutElement>();
            if (le == null)
            {
                le = go.AddComponent<LayoutElement>();
            }
            le.ignoreLayout = true;
            var src = (RectTransform)ui.btnDeploy.transform;
            var rt = (RectTransform)go.transform;
            Vector2 size = src.rect.size;
            rt.anchorMin = Vector2.one;
            rt.anchorMax = Vector2.one;
            rt.pivot = Vector2.one;
            rt.sizeDelta = size;
            rt.anchoredPosition = new Vector2(-Margin, -Margin);
            AutoResolveControl control = go.AddComponent<AutoResolveControl>();
            button.onClick.AddListener(new UnityAction(control.Clicked));
            Plugin.Log.LogInfo("Auto resolve: button in the top-right corner of " + ui.name + " ("
                + ((RectTransform)ui.transform).rect.size + "), size " + size);
        }

        private static bool InBattle()
        {
            return TerrainControl.code != null && !TerrainControl.code.isWorld && TerrainControl.code.initiated
                && UIStrategy.code != null && UIStrategy.code.combatStarted && UIResult.code != null
                && !UIResult.code.gameObject.activeSelf && MapAgent.code != null;
        }

        internal static void Resolve()
        {
            if (!InBattle())
            {
                return;
            }
            MapAgent agent = MapAgent.code;
            int rounds = 0;
            bool weLost = false;
            bool theyLost = false;
            while (rounds < MaxRounds)
            {
                List<NPCGen> ours = agent._Army.GetCanFightSquadsOfUnits();
                ours.AddRange(agent.GetCurAllyCanFightSquadsOfUnits());
                ours.Remove(agent.gen); // you sit it out
                List<NPCGen> theirs = agent.GetCurEnemyCanFightSquadsOfUnits();
                Standing(ours);
                Standing(theirs);
                weLost = ours.Count == 0;
                theyLost = theirs.Count == 0;
                if (weLost || theyLost)
                {
                    break;
                }
                Army.AI_CalculateAutoCombat(ours, theirs);
                rounds++;
            }
            Plugin.Log.LogInfo("Auto resolve: " + rounds + " round(s), " + (theyLost ? "won" : weLost ? "lost"
                : "undecided"));
            if (UIStrategy.code != null && UIStrategy.code.gameObject.activeSelf)
            {
                UIStrategy.code.Close();
            }
            if (!theyLost && !weLost)
            {
                return; // no result rather than a made-up one
            }
            if (theyLost)
            {
                if (TerrainControl.code.passTime <= 5)
                {
                    TerrainControl.code.passTime = 10; // as UIResult.AutoBattle
                }
                TerrainControl.code.CheckCombatResult();
            }
            else
            {
                Lost();
            }
        }

        // The can-fight lists go by the "D" tag, but a soldier killed outright (NPCGen.BeDie) is only Destroyed, which
        // Unity finishes at the end of the frame, so within our loop the dead still count. The game's quick battle
        // waits 1.5 s between rounds; we drop anyone without health instead (AddHP floors it at 0).
        private static void Standing(List<NPCGen> gens)
        {
            for (int i = gens.Count - 1; i >= 0; i--)
            {
                if (gens[i] == null || gens[i].curHealth <= 0f)
                {
                    gens.RemoveAt(i);
                }
            }
        }

        // The loss screen PlayerDie picks when nobody on your side can fight (its own check counts you, and you're
        // still standing, so it would offer "engage without you" instead).
        private static void Lost()
        {
            UIResult r = UIResult.code;
            switch (MapAgent.code.agentAction)
            {
                case MapAgentAction.siege: r.LostInvasion(); break;
                case MapAgentAction.defend: r.LostDefence(); break;
                case MapAgentAction.BreakThrough: r.LostBreakThrough(); break;
                case MapAgentAction.plunder: r.LostPlunder(); break;
                default: r.LostSkirmish(); break; // skirmish and camp, as PlayerDie
            }
        }

        // Hot reload: remove the button.
        internal static void Teardown()
        {
            if (button != null)
            {
                Object.Destroy(button.gameObject);
            }
            button = null;
        }
    }

    internal class AutoResolveControl : MonoBehaviour
    {
        public void Clicked()
        {
            AutoResolve.Resolve();
        }
    }

    [HarmonyPatch]
    internal static class AutoResolvePatches
    {
        private static bool failed;

        // Every frame while the map is open, so the button appears as soon as the fight starts from the map.
        [HarmonyPostfix, HarmonyPatch(typeof(UIStrategy), "Update")]
        private static void MapUpdated(UIStrategy __instance)
        {
            try
            {
                AutoResolve.Opened(__instance);
            }
            catch (System.Exception e)
            {
                if (!failed)
                {
                    failed = true;
                    Plugin.Log.LogError("Auto resolve: " + e);
                }
            }
        }
    }
}
