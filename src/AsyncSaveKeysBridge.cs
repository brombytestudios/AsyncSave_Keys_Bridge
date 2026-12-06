// AsyncSave Keys Bridge: AsyncSave 0.8.0 (MidnightsFX) speichert die Welt im laufenden Betrieb ueber einen eigenen
// Schnappschuss (AsyncSave.Snapshot.ZoneSnapshot.Capture) und ruft dabei ZoneSystem.PrepareSave nie auf. Mods, die sich
// dort einhaengen, fehlen dann im Weltstand - vor allem Path of Valheiman: PoV haengt seine Weltschluessel
// (pov_worldkeys_v1) nur im Postfix von ZoneSystem.PrepareSave an m_tempGlobalKeysSaveClone an. Nach Absturz oder
// hartem Beenden laedt die Welt sonst mit 0 PoV-Schluesseln (Docs\AsyncSave-Weltschluessel.md).
// Die Bruecke haengt sich als Postfix an ZoneSnapshot.Capture, ruft ZoneSystem.PrepareSave (wenige ms, nur Zonen-Daten,
// keine ZDOs) und schreibt dessen Global-Key-Kopie in den Schnappschuss - so wie Valheims ZoneSystem.Save sie schreiben
// wuerde. Danach stellt sie die Temp-Kopien von ZoneSystem wieder her (normal: null, wie nach ZoneSystem.Save).
// Fehlt etwas an AsyncSave (anderes Update) oder geht etwas schief, schaltet sie AsyncSaves Weltspeicherung fuer diese
// Sitzung ab (AsyncSave.Config.Settings.BlockWorldSave): dann speichert der Vanilla-Weg, mit Schluesseln.
// Gehoert nur auf den Server (bzw. den Host). Gebaut mit csc (.NET Framework 4, C# 5):
// Tools\AsyncSaveKeysBridge\Build-AsyncSaveKeysBridge.ps1
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace Senfdeckel.AsyncSaveKeysBridge
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(AsyncSaveGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class AsyncSaveKeysBridgePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "senfdeckel.asyncsavekeysbridge";
        public const string PluginName = "AsyncSave Keys Bridge";
        public const string PluginVersion = "1.0.0";
        const string AsyncSaveGuid = "MidnightsFX.AsyncSave";
        const string PoVKeyPrefix = "pov_worldkeys_v1 ";

        static ManualLogSource log;
        static ConfigEntry<bool> cfgEnabled;

        // AsyncSave.Snapshot.ZoneSnapshot (statische Felder)
        static FieldInfo fSnapKeys, fSnapKeyCount, fSnapFiltered;
        // AsyncSave.Config.Settings.BlockWorldSave()
        static MethodInfo mBlockWorldSave;
        // ZoneSystem
        static MethodInfo mPrepareSave;
        static FieldInfo fGlobalKeys, fTempZones, fTempKeys, fTempLocations;
        static bool blocked;

        void Awake()
        {
            log = Logger;
            cfgEnabled = Config.Bind("General", "Enabled", true,
                "An: PoVs Weltschluessel (und alles andere aus ZoneSystem.PrepareSave) kommen auch in AsyncSaves " +
                "periodische Weltspeicherung. Aus: Bruecke tut nichts.");
            if (!cfgEnabled.Value) { log.LogInfo("Aus (Config). Nichts gepatcht."); return; }
            if (!Chainloader.PluginInfos.ContainsKey(AsyncSaveGuid)) { log.LogInfo("AsyncSave nicht geladen - nichts zu tun."); return; }

            Type tSettings = AccessTools.TypeByName("AsyncSave.Config.Settings");
            mBlockWorldSave = tSettings == null ? null : AccessTools.Method(tSettings, "BlockWorldSave", Type.EmptyTypes);

            Type tSnap = AccessTools.TypeByName("AsyncSave.Snapshot.ZoneSnapshot");
            MethodInfo mCapture = tSnap == null ? null : AccessTools.Method(tSnap, "Capture", new[] { typeof(ZoneSystem) });
            fSnapKeys = tSnap == null ? null : AccessTools.Field(tSnap, "GlobalKeys");
            fSnapKeyCount = tSnap == null ? null : AccessTools.Field(tSnap, "GlobalKeyCount");
            fSnapFiltered = tSnap == null ? null : AccessTools.Field(tSnap, "FilteredKeys");

            mPrepareSave = AccessTools.Method(typeof(ZoneSystem), "PrepareSave", Type.EmptyTypes);
            fGlobalKeys = AccessTools.Field(typeof(ZoneSystem), "m_globalKeys");
            fTempZones = AccessTools.Field(typeof(ZoneSystem), "m_tempGeneratedZonesSaveClone");
            fTempKeys = AccessTools.Field(typeof(ZoneSystem), "m_tempGlobalKeysSaveClone");
            fTempLocations = AccessTools.Field(typeof(ZoneSystem), "m_tempLocationsSaveClone");

            string missing = Missing(mCapture, "ZoneSnapshot.Capture(ZoneSystem)")
                + MissingField(fSnapKeys, typeof(string[]), "ZoneSnapshot.GlobalKeys")
                + MissingField(fSnapKeyCount, typeof(int), "ZoneSnapshot.GlobalKeyCount")
                + MissingField(fSnapFiltered, typeof(string[]), "ZoneSnapshot.FilteredKeys")
                + Missing(mPrepareSave, "ZoneSystem.PrepareSave()")
                + MissingField(fGlobalKeys, typeof(HashSet<string>), "ZoneSystem.m_globalKeys")
                + Missing(fTempZones, "ZoneSystem.m_tempGeneratedZonesSaveClone")
                + MissingField(fTempKeys, typeof(HashSet<string>), "ZoneSystem.m_tempGlobalKeysSaveClone")
                + Missing(fTempLocations, "ZoneSystem.m_tempLocationsSaveClone");
            if (missing.Length > 0)
            {
                Block("AsyncSave oder Valheim passt nicht zur Bruecke (fehlt:" + missing + ")");
                return;
            }

            try
            {
                new Harmony(PluginGuid).Patch(mCapture, null,
                    new HarmonyMethod(typeof(AsyncSaveKeysBridgePlugin).GetMethod("CapturePostfix", BindingFlags.Static | BindingFlags.NonPublic)));
            }
            catch (Exception e)
            {
                Block("Patch auf ZoneSnapshot.Capture fehlgeschlagen: " + e.Message);
                return;
            }
            log.LogInfo("Aktiv: AsyncSave-Schnappschuss bekommt die Global Keys aus ZoneSystem.PrepareSave (inkl. PoV-Weltschluessel).");
        }

        static string Missing(object o, string name) { return o == null ? " " + name : ""; }

        static string MissingField(FieldInfo f, Type t, string name)
        {
            if (f == null) return " " + name;
            if (f.FieldType != t) return " " + name + " (Typ " + f.FieldType.Name + ")";
            return "";
        }

        // Schaltet AsyncSaves Weltspeicherung fuer diese Sitzung ab (Vanilla-Weg = mit Schluesseln).
        static void Block(string why)
        {
            if (blocked) return;
            blocked = true;
            if (mBlockWorldSave != null)
            {
                try
                {
                    mBlockWorldSave.Invoke(null, null);
                    log.LogWarning(why + " -> AsyncSaves Weltspeicherung fuer diese Sitzung aus, Valheim speichert selbst (mit Schluesseln).");
                    return;
                }
                catch (Exception e) { why += " / BlockWorldSave: " + e.Message; }
            }
            log.LogError(why + " -> AsyncSave konnte nicht abgeschaltet werden. PoV-Weltschluessel fehlen in periodischen " +
                "Speicherungen. Abhilfe: MidnightsFX.AsyncSave.cfg [2 - World Save] Enabled = false.");
        }

        static void CapturePostfix(ZoneSystem __0)
        {
            if (blocked || __0 == null) return;
            ZoneSystem zs = __0;
            object oldZones = null, oldKeys = null, oldLocations = null;
            bool saved = false;
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                oldZones = fTempZones.GetValue(zs);
                oldKeys = fTempKeys.GetValue(zs);
                oldLocations = fTempLocations.GetValue(zs);
                saved = true;

                mPrepareSave.Invoke(zs, null);   // Vanilla-Kopien + alle Postfixe (PoV WorldKeys/Save u. a.)
                HashSet<string> keys = (HashSet<string>)fTempKeys.GetValue(zs);
                if (keys == null) throw new InvalidOperationException("ZoneSystem.PrepareSave lieferte keine Global-Key-Kopie.");

                string[] arr = (string[])fSnapKeys.GetValue(null);
                if (arr == null || arr.Length < keys.Count) arr = new string[Math.Max(16, keys.Count)];
                keys.CopyTo(arr, 0);
                string[] filtered = (string[])fSnapFiltered.GetValue(null);
                if (filtered == null || filtered.Length < keys.Count) fSnapFiltered.SetValue(null, new string[arr.Length]);
                fSnapKeys.SetValue(null, arr);
                fSnapKeyCount.SetValue(null, keys.Count);

                bool pov = false;
                foreach (string k in keys)
                    if (k != null && k.StartsWith(PoVKeyPrefix, StringComparison.OrdinalIgnoreCase)) { pov = true; break; }
                HashSet<string> game = (HashSet<string>)fGlobalKeys.GetValue(zs);
                sw.Stop();
                log.LogInfo(string.Format("AsyncSave-Schnappschuss: {0} Global Keys geschrieben (Spiel {1}), PoV-Weltschluessel {2}, {3:0.0} ms.",
                    keys.Count, game == null ? -1 : game.Count, pov ? "ja" : "nein", sw.Elapsed.TotalMilliseconds));
            }
            catch (Exception e)
            {
                Block("Fehler im Schnappschuss: " + e.GetType().Name + ": " + e.Message +
                    " (diese Speicherung ohne Bruecke)");
            }
            finally
            {
                if (saved)
                {
                    // Temp-Kopien wie vorher (normal null, wie nach ZoneSystem.Save); eine laufende Vanilla-Speicherung bleibt unberuehrt.
                    try
                    {
                        fTempZones.SetValue(zs, oldZones);
                        fTempKeys.SetValue(zs, oldKeys);
                        fTempLocations.SetValue(zs, oldLocations);
                    }
                    catch (Exception e) { log.LogError("Temp-Kopien nicht zurueckgesetzt: " + e.Message); }
                }
            }
        }
    }
}
