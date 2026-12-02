using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

/// <summary>
/// End-to-end play test of Client Briefs &amp; Evaluation in the real scene:
/// start level 1, build the house without its bed (live brief fails on the
/// bedroom), fix it (live brief passes), submit -> confirm dialog -> NPC tour on
/// the runtime NavMesh -> skip -> report -> back to build.
///
/// [Explicit]: it plays the game and so writes the level autosave. The JSON
/// saves are snapshotted and restored, but PlayerPrefs (tips seen, tutorial)
/// are not, so run it by name, ideally in a copy of the project.
/// </summary>
[Explicit("Plays SampleScene and writes save data; run by name.")]
public class ClientEvaluationPlayModeTests
{
    const string Scene = "Assets/Scenes/SampleScene.unity";
    static Dictionary<string, byte[]> savedFiles;
    static bool optionsWere;
    static UnityEditor.EnterPlayModeOptions optionsBefore;

    static void Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
              .Invoke(target, args);

    static bool Press(string name)
    {
        foreach (var b in Object.FindObjectsByType<UnityEngine.UI.Button>())
            if (b.name == name && b.isActiveAndEnabled) { b.onClick.Invoke(); return true; }
        return false;
    }

    static IEnumerator Until(System.Func<bool> cond, float seconds, string what)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!cond())
        {
            if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out waiting for " + what);
            yield return null;
        }
    }

    static void SnapshotSaves()
    {
        savedFiles = new Dictionary<string, byte[]>();
        foreach (var f in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            savedFiles[f] = File.ReadAllBytes(f);
    }

    static void RestoreSaves()
    {
        if (savedFiles == null) return;
        foreach (var f in Directory.GetFiles(Application.persistentDataPath, "*.json"))
            if (!savedFiles.ContainsKey(f)) File.Delete(f);
        foreach (var kv in savedFiles) File.WriteAllBytes(kv.Key, kv.Value);
        savedFiles = null;
    }

    [UnityTest]
    public IEnumerator Play_FailThenFix_Submit_Tour_Report()
    {
        SnapshotSaves();
        try
        {
            EditorSceneManager.OpenScene(Scene, OpenSceneMode.Single);
            // no domain reload: the test's iterator has to survive entering Play
            optionsWere = UnityEditor.EditorSettings.enterPlayModeOptionsEnabled;
            optionsBefore = UnityEditor.EditorSettings.enterPlayModeOptions;
            UnityEditor.EditorSettings.enterPlayModeOptionsEnabled = true;
            UnityEditor.EditorSettings.enterPlayModeOptions = UnityEditor.EnterPlayModeOptions.DisableDomainReload;
            yield return new EnterPlayMode();
            yield return null;
            Debug.Log("[E2E] in play mode: " + Application.isPlaying);

            var ui = Object.FindAnyObjectByType<GameUI>();
            var grid = Object.FindAnyObjectByType<GridSystem>();
            var mission = Object.FindAnyObjectByType<MissionManager>();
            Assert.IsNotNull(ui); Assert.IsNotNull(grid); Assert.IsNotNull(mission);

            Debug.Log("[E2E] found ui/grid/mission");
            Call(ui, "StartLevel", 1);
            Debug.Log("[E2E] level started");
            yield return null;
            Assert.IsTrue(mission.StoryActive, "level 1 should be a story job");
            var svc = EvaluationService.Instance;
            Assert.IsNotNull(svc, "EvaluationService is created by the UI");

            // fail: the reference house without its bed
            var kit = new HouseKit(grid);
            kit.Clear();
            kit.Reference(mission.LevelIndex);
            foreach (var f in grid.EnumerateFurniture())
                if (f.itemName == "Bed") { grid.RemoveFurniture(f); break; }
            var broken = svc.Refresh();
            Assert.IsFalse(broken.passed);
            Assert.IsTrue(broken.requirements.Exists(r => r.MustHave && !r.pass && r.id == "rooms.bedroom"),
                "the bedroom must-have should fail without a bed");

            // fix: the full reference house
            kit.Clear();
            kit.Reference(mission.LevelIndex);
            yield return Until(() => svc.Live != null && svc.Live.mustMet == svc.Live.mustTotal, 5f, "the live brief to pass");

            // submit -> confirm
            Call(ui, "SubmitMission");
            Assert.AreEqual(GameUI.SubmissionState.Confirming, ui.SubmitState);
            Assert.IsTrue(ClientBriefPanel.ModalOpen, "confirm dialog open");
            Assert.IsTrue(Press("Button_Submit"));

            // tour: the NPC walks on the runtime NavMesh
            Assert.AreEqual(GameUI.SubmissionState.Touring, ui.SubmitState);
            var frozen = mission.LastResult;
            Assert.IsNotNull(frozen); Assert.IsTrue(frozen.passed);
            Assert.IsTrue(ClientTourDirector.Active, "desktop: the NPC tour should be playing");
            {
                yield return Until(() => Object.FindAnyObjectByType<ClientNPC>() != null, 3f, "the client NPC");
                var npc = Object.FindAnyObjectByType<ClientNPC>();
                var agent = npc.GetComponent<NavMeshAgent>();
                Assert.IsNotNull(agent); Assert.IsTrue(agent.isOnNavMesh, "NPC stands on the house NavMesh");
                Vector3 start = npc.transform.position;
                yield return Until(() => (npc.transform.position - start).sqrMagnitude > 0.25f, 15f, "the NPC to walk");
                Debug.Log($"[E2E] NPC walked {(npc.transform.position - start).magnitude:0.00} m");
                ClientTourDirector.Instance.Skip();
            }
            yield return Until(() => ui.SubmitState == GameUI.SubmissionState.Report, 5f, "the report");

            // the report reads the frozen result; leaving it changes nothing
            Assert.AreSame(frozen, mission.LastResult);
            int xp = mission.CareerXP;
            Assert.IsTrue(Press("Button_Back to build"));
            Assert.AreEqual(GameUI.SubmissionState.Idle, ui.SubmitState);
            Assert.IsFalse(ClientBriefPanel.ModalOpen);
            Assert.AreEqual(xp, mission.CareerXP);

            yield return new ExitPlayMode();
        }
        finally
        {
            UnityEditor.EditorSettings.enterPlayModeOptionsEnabled = optionsWere;
            UnityEditor.EditorSettings.enterPlayModeOptions = optionsBefore;
            RestoreSaves();
        }
    }
}
