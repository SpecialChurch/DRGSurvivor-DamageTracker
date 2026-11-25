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
        public const string Version = "0.3.1";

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

        private void Update() { Tracker.Tick(Time.deltaTime); Icons.Pump(); }

        private void OnGUI()
        {
            Hud.OnGUI();
            Review.OnGUI();
        }

        private void OnApplicationQuit()
        {
            if (Tracker.Run != null) Tracker.OnState(EGameState.MENU);
        }
    }
}
