// DamageTracker for Deep Rock Galactic Survivor (BepInEx 6 IL2CPP)
// Author: Turtle-12
// Tracks damage per source, status application, crits and a per run timeline. Read only.

using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "turtle12.drgsurvivor.damagetracker";
        public const string Name = "DamageTracker";
        public const string Version = "0.3.6";

        internal static BepInEx.Logging.ManualLogSource L;

        public override void Load()
        {
            L = Log;
            Settings.Bind(Config);
            ClassInjector.RegisterTypeInIl2Cpp<Driver>();
            Hooks.Apply(Guid);

            var go = new GameObject("DamageTrackerDriver");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<Driver>();

            Log.LogInfo(Name + " " + Version + " loaded");
        }
    }

    // One injected component: ticks the tracker and draws everything with IMGUI.
    public class Driver : MonoBehaviour
    {
        public Driver(IntPtr ptr) : base(ptr) { }

        private float hudOff, reviewOff;
        private bool warmed;

        private void Update()
        {
            Perf.On = Settings.DebugLog.Value;
            Perf.Frame(Time.unscaledDeltaTime);
            long t = Perf.T();
            Tracker.Tick(Time.deltaTime);
            Perf.Add(Sec.Tick, t);
            Icons.Pump();
        }

        // A drawing error is logged a few times, the GUI state is put back, and that part sits out for two seconds.
        private void OnGUI()
        {
            float now = Time.unscaledTime;
            // Styles are built in the menu, so the first run does not pay for it. GUI calls only work in here.
            if (!warmed && Tracker.State == EGameState.MENU && now > 3f && Event.current.type == EventType.Repaint)
            {
                warmed = true;
                try { Hud.Warm(); } catch (Exception e) { Guard.Fail("Warm up", e); }
            }
            if (warmed && Tracker.State == EGameState.MENU)
            {
                try { Probe.Run(); } catch (Exception e) { Guard.Fail("Probe", e); }
            }
            if (now >= hudOff)
            {
                try { Hud.OnGUI(); }
                catch (Exception e) { Guard.Fail("HUD", e); Recover(e); hudOff = now + 2f; }
            }
            if (now >= reviewOff)
            {
                try { Review.OnGUI(); }
                catch (Exception e) { Guard.Fail("Review", e); Recover(e); Review.Abort(); reviewOff = now + 2f; }
            }
        }

        private static void Recover(Exception e)
        {
            Gfx.Recover();
            if (e is Il2CppInterop.Runtime.ObjectCollectedException) Icons.Drop();
        }

        private void OnApplicationQuit()
        {
            if (Tracker.Run != null) Tracker.OnState(EGameState.MENU);
        }
    }
}
