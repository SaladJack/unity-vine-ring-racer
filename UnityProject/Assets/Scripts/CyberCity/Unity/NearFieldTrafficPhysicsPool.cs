using System;
using System.Collections.Generic;
using CyberCity.Core;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace CyberCity.Unity
{
    /// <summary>
    /// Pre-allocated pool managing seamless promotion/demotion between far-field ECS static mesh
    /// instances and near-field Rigidbody physics vehicles using hysteresis radii.
    /// </summary>
    public sealed class NearFieldTrafficPhysicsPool
    {
        public int MaxPoolSize { get; }
        public int ActivePhysicsCount { get; private set; }
        public int TotalPromotions { get; private set; }
        public int TotalDemotions { get; private set; }

        private readonly CyberPhysicsVehicle[] _slots;
        private readonly Dictionary<int, int> _vehicleToSlot = new Dictionary<int, int>();
        private readonly Transform _poolRoot;
        private readonly CyberCityAssetCatalog _catalog;
        private readonly Material[][] _cachedVariantMaterials;

        private struct PromotionCandidate
        {
            public int Index;
            public Entity Entity;
            public float Distance;
        }

        private static readonly Comparison<PromotionCandidate> CandidateComparer =
            (a, b) => a.Distance.CompareTo(b.Distance);

        private readonly List<PromotionCandidate> _candidates = new List<PromotionCandidate>(64);

        public NearFieldTrafficPhysicsPool(Transform parent, CyberCityAssetCatalog catalog, int maxPoolSize = 24)
        {
            MaxPoolSize = Mathf.Max(1, maxPoolSize);
            _catalog = catalog;
            _poolRoot = new GameObject("NearFieldPhysicsVehiclePool").transform;
            _poolRoot.SetParent(parent, false);

            int variantCount = Mathf.Max(1, _catalog.VehicleLod0Meshes.Length);
            _cachedVariantMaterials = new Material[variantCount][];
            for (int v = 0; v < variantCount; v++)
            {
                var body = v < _catalog.VehicleBodyMaterials.Length ? _catalog.VehicleBodyMaterials[v] : null;
                _cachedVariantMaterials[v] = new[] { body, _catalog.VehicleTrimMaterial, _catalog.VehicleHeadlightMaterial, _catalog.VehicleTaillightMaterial };
            }

            _slots = new CyberPhysicsVehicle[MaxPoolSize];
            for (int i = 0; i < MaxPoolSize; i++)
            {
                var go = new GameObject($"CyberPhysicsVehicle_{i:00}", typeof(Rigidbody), typeof(BoxCollider), typeof(CyberPhysicsVehicle));
                go.transform.SetParent(_poolRoot, false);
                var pv = go.GetComponent<CyberPhysicsVehicle>();
                pv.Initialize(i);
                _slots[i] = pv;
            }
        }

        public void SyncAndUpdateLod(EntityManager em, EntityQuery vehicleQuery, ref CityGraphBlob graph, float nearEnterRadius, float nearExitRadius)
        {
            var entities = vehicleQuery.ToEntityArray(Allocator.Temp);
            var vehs = vehicleQuery.ToComponentDataArray<TrafficVehicleComponent>(Allocator.Temp);
            var lods = vehicleQuery.ToComponentDataArray<VehicleLodComponent>(Allocator.Temp);

            SyncAndUpdateLod(em, entities, vehs, lods, ref graph, nearEnterRadius, nearExitRadius);

            entities.Dispose();
            vehs.Dispose();
            lods.Dispose();
        }

        public void SyncAndUpdateLod(
            EntityManager em,
            NativeArray<Entity> entities,
            NativeArray<TrafficVehicleComponent> vehs,
            NativeArray<VehicleLodComponent> lods,
            ref CityGraphBlob graph,
            float nearEnterRadius,
            float nearExitRadius)
        {
            _candidates.Clear();

            // 1. Demote vehicles outside hysteresis exit radius & sync active ones
            for (int i = 0; i < entities.Length; i++)
            {
                var lod = lods[i];
                var veh = vehs[i];
                float dist = lod.DistanceToViewer;

                if (lod.CurrentLod == VehicleLodMode.NearFieldPhysics && lod.PhysicsPoolSlot >= 0 && lod.PhysicsPoolSlot < MaxPoolSize)
                {
                    var slot = _slots[lod.PhysicsPoolSlot];
                    if (slot.IsActiveInWorld && slot.BoundVehicleId == veh.VehicleId)
                    {
                        slot.SyncBackToEcs(ref veh, ref graph);
                        vehs[i] = veh;
                        em.SetComponentData(entities[i], veh);
                    }

                    if (dist >= nearExitRadius)
                    {
                        slot.Deactivate();
                        _vehicleToSlot.Remove(veh.VehicleId);
                        lod.CurrentLod = VehicleLodMode.FarFieldStaticInstance;
                        lod.PhysicsPoolSlot = -1;
                        lods[i] = lod;
                        em.SetComponentData(entities[i], lod);
                        ActivePhysicsCount = Mathf.Max(0, ActivePhysicsCount - 1);
                        TotalDemotions++;
                    }
                }
                else if (lod.CurrentLod == VehicleLodMode.FarFieldStaticInstance && dist <= nearEnterRadius)
                {
                    _candidates.Add(new PromotionCandidate { Index = i, Entity = entities[i], Distance = dist });
                }
            }

            // 2. Promote closest far-field vehicles entering near-field radius into free pool slots
            if (_candidates.Count > 0 && ActivePhysicsCount < MaxPoolSize)
            {
                _candidates.Sort(CandidateComparer);
                for (int c = 0; c < _candidates.Count && ActivePhysicsCount < MaxPoolSize; c++)
                {
                    int freeSlot = FindFreeSlot();
                    if (freeSlot < 0) break;

                    int idx = _candidates[c].Index;
                    Entity ent = _candidates[c].Entity;
                    var veh = vehs[idx];
                    var lod = lods[idx];

                    int variant = Mathf.Clamp(veh.VariantIndex, 0, _catalog.VehicleLod0Meshes.Length - 1);
                    Mesh lod0 = _catalog.VehicleLod0Meshes[variant];
                    Material[] mats = _cachedVariantMaterials[variant];
                    Color tint = new Color(veh.ColorTint.x, veh.ColorTint.y, veh.ColorTint.z, 1f);

                    _slots[freeSlot].ActivateFromEcs(ent, veh, lod0, mats, tint);
                    _vehicleToSlot[veh.VehicleId] = freeSlot;
                    lod.CurrentLod = VehicleLodMode.NearFieldPhysics;
                    lod.PhysicsPoolSlot = freeSlot;
                    lods[idx] = lod;
                    em.SetComponentData(ent, lod);
                    ActivePhysicsCount++;
                    TotalPromotions++;
                }
            }
        }

        public void StepPhysicsVehicles(EntityManager em, ref CityGraphBlob graph, float dt)
        {
            if (ActivePhysicsCount == 0) return;

            for (int i = 0; i < MaxPoolSize; i++)
            {
                var slot = _slots[i];
                if (!slot.IsActiveInWorld || slot.BoundEntity == Entity.Null || !em.Exists(slot.BoundEntity)) continue;
                var veh = em.GetComponentData<TrafficVehicleComponent>(slot.BoundEntity);
                slot.StepPhysics(veh, ref graph, dt);
            }
        }

        public void StepPhysicsVehicles(EntityManager em, EntityQuery vehicleQuery, ref CityGraphBlob graph, float dt)
        {
            StepPhysicsVehicles(em, ref graph, dt);
        }

        private int FindFreeSlot()
        {
            for (int i = 0; i < MaxPoolSize; i++)
            {
                if (!_slots[i].IsActiveInWorld) return i;
            }
            return -1;
        }
    }
}
