using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteEntitySystem;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Together;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;


namespace KrokoshaCasualtiesMP_DISABLED_STATE; 


internal class KrokoshaCasualtiesMP_DISABLED_BUTTON_HANDLER : MonoBehaviour {
    internal static bool ON_CLICK_WILL_ENABLE_THE_MOD = true;
    GameObject MP_LINK_BUTTON = null;
    public static Sprite mpmod_icon = null;
    void Awake() {
        try {
            mpmod_icon = Together.CoopModAssets.LoadSprite("mp.png");
        } catch (Exception ex) {
            doerror(ex.ToString());
        }
#if !DONT_RESTART_IF_RESTART_BULLSHIT
        try {
            KSteam.CheckSteam();
        } catch (Exception ex) {
            doerror("Attempt to load steam" + ex.ToString());
        }
#endif
        Application.runInBackground = false;
    }

    void DoTheNormalButton() { // if it cant create the button, the person is better off just playing singleplayer
        if (MP_LINK_BUTTON == null) {
            PreRunScript prerun = PreRunScript.instance;
            if (prerun != null) {//is in main menu

                try {
                    Transform credits = prerun.transform.Find("Credits");
                    Transform trans = prerun.transform.Find("Credits/TranslationRepo");
                    if (trans != null) {
                        MP_LINK_BUTTON = GameObject.Instantiate(trans.gameObject, prerun.transform, false).gameObject;
                        MP_LINK_BUTTON.name = "KROKMP_BUTTON_LINK";

                        RectTransform rt = MP_LINK_BUTTON.GetComponent<RectTransform>();
                        //rt.anchoredPosition = new Vector2(50 + 90, rt.anchoredPosition.y);
                        rt.anchoredPosition = new Vector2(50, rt.anchoredPosition.y);
                        rt.SetSiblingIndex(credits.GetSiblingIndex());

                        UITooltip tt = MP_LINK_BUTTON.GetComponent<UITooltip>();

                        string tool = ON_CLICK_WILL_ENABLE_THE_MOD ? "mainmenu_mp_button_tooltip_lastresort_enable_mod" : "mainmenu_mp_button_tooltip_lastresort_disable_mod";

                        tt.localeName = Lang.localePrefixTag + tool;
                        tt.skipLocale = true;

                        tt.tipName = Lang.Get(tool);

                        Image img = MP_LINK_BUTTON.GetComponent<Image>();
                        img.sprite = mpmod_icon;
                        img.color = Color.red;

                        Button button = MP_LINK_BUTTON.GetComponent<UnityEngine.UI.Button>();
                        button.onClick.RemoveAllListeners();
                        button.onClick.SetPersistentListenerState(0, UnityEngine.Events.UnityEventCallState.Off);
                        button.onClick.AddListener(() => {

                            PlayerPrefsExtended.SetBool(Plugin.FORCEDISABLE_PLAYERPREF_KEY, !ON_CLICK_WILL_ENABLE_THE_MOD);

                            try {
                                PlayerPrefs.Save();
                                log.l($"SET {Plugin.FORCEDISABLE_PLAYERPREF_KEY} => {ON_CLICK_WILL_ENABLE_THE_MOD}");
                            } catch (System.Exception e) {
                            }

                            if (ON_CLICK_WILL_ENABLE_THE_MOD) {

                            } else {

                            }
                            Plugin.RestartGame();

                        });
                    }

                } catch (System.Exception e) {
                    doerror("DoTheNormalButton failure " + e.ToString());
                }

            }
        }
    }
    void Update() {
        if (mpmod_icon == null) {
            return; // its fucked then
        }

        try {
            DoTheNormalButton();
        } catch (Exception ex) {
            doerror(ex.ToString());
        }
    }
    int errorcounter = 0;
    void doerror(string str) {
        if (errorcounter < 3) {
            errorcounter++;

            str = "KrokoshaCasualtiesMP_DISABLED: " + str + "\nFULL STACKTRACE:\n" + new StackTrace();

            if (Together.Plugin.log != null) {
                Together.Plugin.log.LogError(str);
            } else {
                print(str);
            }
        }
    }
}






