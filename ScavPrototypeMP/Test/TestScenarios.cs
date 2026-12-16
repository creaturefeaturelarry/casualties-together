using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteEntitySystem;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Together;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Together;



public static class TestScenarios {
#if !RELEASE

    static IEnumerator amputate_and_regrow() {
        while (!Util.IsWorldGenerated()) { yield return new WaitForSeconds(0.1f); }
        if (!Plugin.cmd_start__is_client) {

            yield return new WaitForSecondsRealtime(0.1f);

            Con.RunCommand($"tp @a -3.25 67.75");

            yield return new WaitForSecondsRealtime(0.2f);
            Body body = ScavPlayer.GetBodyFromClientId(1);

            body.limbs[3].Dismember();
            yield return new WaitForSecondsRealtime(0.1f);
            body.limbs[6].Dismember();
            yield return new WaitForSecondsRealtime(0.1f);
            body.limbs[12].Dismember();
            yield return new WaitForSecondsRealtime(0.1f);
            body.limbs[9].Dismember();
            yield return new WaitForSecondsRealtime(0.1f);
            body.limbs[0].Dismember();
            yield return new WaitForSecondsRealtime(0.1f);
            body.limbs[2].Dismember();

            yield return new WaitForSecondsRealtime(0.1f);
            body.limbs[1].Dismember();

            yield return new WaitForSecondsRealtime(1.0f);
            body.ResetHealth();
            body.shock = 0;
            body.Stand(true);

        } else {
            Body body = Util.GetLocalBody();

            yield return new WaitForSecondsRealtime(1.9f);
            while (body.limbs[0].dismembered) { yield return new WaitForSeconds(0.1f); }
            body.ResetHealth();
            body.shock = 0;
            body.Stand(true);
            yield return new WaitForSecondsRealtime(0.1f);
            body.Jump();

        }
    }

    static IEnumerator jungle_perf() {
        while (!Util.IsWorldGenerated()) { yield return new WaitForSeconds(0.1f); }

        Con.RunCommand("volume 0.011", true);

        if (!Plugin.cmd_start__is_client) {
            //yield return new WaitForSecondsRealtime(1f);
            Multiplayer.rules.ScatterPunishDistance = 1500;
            Multiplayer.ApplyGameRules();

            //worldGeneration.world.baseLootRarity = 4;
            WorldGeneration.world.trapRarityMultiplier = 4;
            Con.RunCommand("skiplayer 4", true);

            yield return new WaitForSecondsRealtime(3f);

            while (!Util.IsInWorld() || WorldGeneration.world.generatingWorld) { yield return new WaitForSeconds(0.1f); }
            yield return new WaitForSeconds(2.0f);


            Con.RunCommand("give @a pistol shotgun mp3player shotgun legpouch bigpack paincream waterbottle foliage foliage foliage foliage bandage foliage tourniquet splint bandage experimentflesh rifle machete bikehelmet hoodie sneakers fentanyl shotgun riflemagazine dynamite", true);

            yield return new WaitForSeconds(2.0f);

            Con.RunCommand("godmode", true);

            while (!WorldGeneration.world.generatingWorld) {
                yield return new WaitForSeconds(5f);

                if (ScavPlayer.BodyToPlayerDict.All(x => x.Key.moveDir == Vector2.zero)) {
                    Con.RunCommand($"tp {Mathf.Round(UnityEngine.Random.Range(-1f, 1f) * 500)},{Mathf.Round(UnityEngine.Random.Range(-1f, 1f) * 500)} @r");
                }
            }


        } else {


        }


    }

    static IEnumerator sleep_test() {

        if (!Plugin.cmd_start__is_client) {
            //yield return new WaitForSecondsRealtime(1f);
            Multiplayer.rules.EnableSleep = true;
            Multiplayer.ApplyGameRules();


            yield return new WaitForSecondsRealtime(3f);

            while (!Util.IsWorldGenerated()) { yield return new WaitForSeconds(0.1f); }
            yield return new WaitForSeconds(2.0f);

            Con.RunCommand("setbodyfield energy 20 @a", true);
            foreach (ScavPlayer item in ScavPlayer.BodyToPlayerDict.Values) {
                MedicalSync.Server_QueueSendCharacterHealth(item.netBody);
            }

            yield return new WaitForSeconds(2.0f);


            if (Util.TryGetLocalBody(out Body lb)) {
                //lb.TakeANap();
                WoundView.view.TakeANap();
            }


        } else {

            while (!Util.IsWorldGenerated()) { yield return new WaitForSeconds(0.1f); }
            yield return new WaitForSeconds(7.0f);

            Con.RunCommand("setbodyfield energy 13", true);
            Multiplayer.rules.EnableSleep = true;

            WoundView.view.TakeANap();
        }

    }

    static IEnumerator save_test() {
        while (!Util.IsWorldGenerated()) { yield return new WaitForSeconds(0.1f); }
        Con.RunCommand("volume 0.011", true);

        if (!Plugin.cmd_start__is_client) {

            Con.RunCommand("give @a fentanyl");
            Con.RunCommand("give id:1 hoodie pistol");

            yield return new WaitForSecondsRealtime(3f);

            Con.RunCommand("saveandquit 1");

        } else {

        }

    }

    static IEnumerator saveload_test() {
        while (!Util.IsWorldGenerated()) { yield return new WaitForSeconds(0.1f); }
        Con.RunCommand("volume 0.011", true);


        if (!Plugin.cmd_start__is_client) {

            Con.RunCommand("give @a fentanyl");
            Con.RunCommand("give id:1 hoodie pistol");

            yield return new WaitForSecondsRealtime(3f);

            Con.RunCommand("saveandquit 1");

            yield return new WaitForSecondsRealtime(2f);

            PrintTree(Path.Combine(Application.persistentDataPath, "mp_saves"));

            yield return new WaitForSecondsRealtime(1f);


            PreRunScript prs = PreRunScript.instance;
            if (prs != null) {
                prs.LoadRun();
            }
            yield return new WaitForSecondsRealtime(3f);

        } else {


        }


    }
    
    static IEnumerator cpr_test() {
        while (!Util.IsWorldGenerated()) { yield return new WaitForSeconds(0.1f); }
        if (!Plugin.cmd_start__is_client) {

            yield return new WaitForSecondsRealtime(0.1f);

            Con.RunCommand($"give @a legpouch bigpack aed manualdefibrillator bandage shotgun morphine");

            yield return new WaitForSecondsRealtime(1f);

            while (!Application.isFocused) {
                yield return new WaitForSecondsRealtime(0.1f);
            }
            while (true) {
                yield return new WaitForSecondsRealtime(0.4f);

                Together.log.l("STOPPING HEART, press Mouse3 to continue");
                Body body = Con.GetBodyForCommand("@r", null).body;

                body.heartRate = 0;

                yield return new WaitForSecondsRealtime(1f);

                while (!Input.GetKey(KeyCode.Mouse3)) {
                    yield return new WaitForSecondsRealtime(0.1f);
                }
                Together.log.l("DEFIBRILATION, press Mouse3 to continue");

                body.fibrillationProgress = 90;

                yield return new WaitForSecondsRealtime(1f);

                while (!Input.GetKey(KeyCode.Mouse3)) {
                    yield return new WaitForSecondsRealtime(0.1f);
                }
            }

        } else {
            Body body = Util.GetLocalBody();


        }


    }

    static IEnumerator decaytest() {
        while (!Util.IsWorldGenerated()) { yield return new WaitForSeconds(0.1f); }
        Body body = Util.GetLocalBody();
        if (!Plugin.cmd_start__is_client) {

            yield return new WaitForSecondsRealtime(0.1f);

            GameObject lp = Con.SpawnThingOnPlayer("foliagebag", body, true);
            Con.SpawnThingOnPlayer("pizzaslice", body, true, lp);

            //con.RunCommand($"give @a foliagebag bandage foliagebag pizzaslice foliagebag foliagebag bandage bandage foliagebag bigpack bandage bandage bandage");

            yield return new WaitForSecondsRealtime(1f);


        } else {


        }
    }

#endif



    public static void PrintTree(string path, string indent = "") {
        try {
            if (String.IsNullOrEmpty(indent)) {
                Plugin.log.LogInfo($"PrintTree: {path}");
            }
            if (!Directory.Exists(path)) {
                return;
            }
            var name = Path.GetFileName(path) is { Length: > 0 } n ? n : path;
            Plugin.log.LogInfo(" - " + name);
            indent += " -  ";

            var entries = Directory.GetFileSystemEntries(path)
                .OrderBy(e => Directory.Exists(e))
                .ThenBy(e => Path.GetFileName(e))
                .ToList();

            for (int i = 0; i < entries.Count; i++) {
                PrintTree(entries[i], indent);
            }
        } catch (Exception e) {
            //log.error(e);
        }
    }



}



