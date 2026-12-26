using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using MelonLoader;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace CrucibleRestoration
{
    internal readonly record struct EchoBagMarker(int Owner, float X, float Y, float Z);

    // Main thread only. The verified simulation owns the balance and contact test.
    // This view never spawns a Quantum inventory, interaction, sound or map marker.
    internal static class EchoBagView
    {
        // OpenBeta droppedItemBagData -> droppedItemBagViewData -> ViewPrefabRef.
        private const string BagKey = "pooled_prefab_bc9ac21e0623ad246ae9d901cdbff1a6";
        private static readonly List<(EchoBagMarker Marker, GameObject Root)> Visible = new(4);
        private static AsyncOperationHandle<GameObject> _handle;
        private static int _failures, _retryDelay;

        internal static void Update(EchoBagMarker[] markers)
        {
            try
            {
                for (int i = Visible.Count - 1; i >= 0; i--)
                {
                    var bag = Visible[i];
                    if (bag.Root != null && markers != null && Array.IndexOf(markers, bag.Marker) >= 0) continue;
                    Visible.RemoveAt(i);
                    Destroy(bag.Root);
                }

                if (markers == null || markers.Length == 0 || Visible.Count == markers.Length || _failures >= 3)
                    return;
                if (_retryDelay > 0) { _retryDelay--; return; }
                if (_handle == null)
                    _handle = Addressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)BagKey);
                if (!_handle.IsValid()) throw new InvalidOperationException();
                if (!_handle.IsDone) return;
                if (_handle.Status != AsyncOperationStatus.Succeeded || _handle.Result == null)
                    throw new InvalidOperationException();

                foreach (var marker in markers)
                {
                    bool found = false;
                    foreach (var bag in Visible)
                        if (bag.Marker == marker) { found = true; break; }
                    if (!found) Visible.Add((marker, Create(_handle.Result, marker)));
                }
                _failures = 0;
            }
            catch (Exception ex)
            {
                if (Visible.Count == 0) ReleaseHandle();
                _retryDelay = 120;
                if (++_failures == 1)
                    MelonLogger.Warning($"[echo-bag] Unable to show the recovery bag ({ex.GetType().Name}).");
            }
        }

        private static GameObject Create(GameObject prefab, EchoBagMarker marker)
        {
            var models = prefab.transform.Find("models");
            var view = prefab.GetComponent(Il2CppType.Of<DroppedItemBagView>())?.TryCast<DroppedItemBagView>();
            var effects = view?.LocalPlayerBagEffects;
            if (effects == null) effects = prefab.transform.Find("effects")?.gameObject;
            if (models == null || effects == null || effects == prefab)
                throw new InvalidOperationException();

            var root = new GameObject("EchoTrialRecoveryBag");
            try
            {
                // Keep the hierarchy inactive until the rendering branches are isolated.
                // Do not clone the parent DroppedItemBagView, canvas or chest actions.
                root.SetActive(false);
                root.transform.position = new Vector3(marker.X, marker.Y, marker.Z);
                Object.Instantiate(models.gameObject, root.transform).SetActive(true);
                if (!effects.transform.IsChildOf(models))
                    Object.Instantiate(effects, root.transform).SetActive(true);
                foreach (var script in root.GetComponentsInChildren(Il2CppType.Of<MonoBehaviour>(), true))
                    if (script != null) Object.DestroyImmediate(script);
                if (root.GetComponentsInChildren(Il2CppType.Of<MonoBehaviour>(), true).Length != 0)
                    throw new InvalidOperationException();

                // The stripped scripts own the native light and animator. Neither
                // should register with the scene when this static model appears.
                foreach (var component in root.GetComponentsInChildren(Il2CppType.Of<Behaviour>(), true))
                    component.Cast<Behaviour>().enabled = false;

                // Both native flare_4 and dots_3 use vertex RGB. Override only the
                // cloned particles and their lifetime color, leaving shared materials intact.
                var particles = root.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true);
                if (particles.Length == 0) throw new InvalidOperationException();
                var gold = new Color(1f, 0.67f, 0.10f, 1f);
                var fade = new Gradient();
                fade.SetKeys(
                    new Il2CppStructArray<GradientColorKey>(new[] {
                        new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }),
                    new Il2CppStructArray<GradientAlphaKey>(new[] {
                        new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f),
                        new GradientAlphaKey(1f, 0.65f), new GradientAlphaKey(0f, 1f) }));
                foreach (var component in particles)
                {
                    var system = component.Cast<ParticleSystem>();
                    // Native local-player effects can start hidden inside models.
                    for (var node = system.transform; node != null && node != root.transform; node = node.parent)
                        node.gameObject.SetActive(true);
                    var main = system.main;
                    main.loop = true;
                    main.playOnAwake = false;
                    main.startColor = new ParticleSystem.MinMaxGradient(gold);
                    var lifetime = system.colorOverLifetime;
                    lifetime.color = new ParticleSystem.MinMaxGradient(fade);
                }
                root.SetActive(true);
                foreach (var component in particles) component.Cast<ParticleSystem>().Play(false);
                return root;
            }
            catch
            {
                Destroy(root);
                throw;
            }
        }

        private static void Destroy(GameObject root)
        {
            try { if (root != null) Object.Destroy(root); }
            catch (Exception) { /* Scene teardown may already own this object. */ }
        }

        private static void ReleaseHandle()
        {
            var handle = _handle;
            _handle = null;
            try { if (handle != null && handle.IsValid()) Addressables.Release<GameObject>(handle); }
            catch (Exception) { /* Addressables may already have shut down. */ }
        }

        internal static void Clear()
        {
            foreach (var bag in Visible) Destroy(bag.Root);
            Visible.Clear();
            ReleaseHandle();
            _retryDelay = _failures = 0;
        }
    }
}
