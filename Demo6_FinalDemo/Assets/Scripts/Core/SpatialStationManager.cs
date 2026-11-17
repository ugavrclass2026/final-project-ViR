using System;
using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Where each arcade station lives in the room: position, rotation, activation radius.
    ///
    /// Milestone 1: positions are relative to where the player starts the app, and can be
    /// manually moved ("Move here" in the F1 debug panel). Overrides are saved in PlayerPrefs.
    /// Milestone 4: swap the storage for Meta Spatial Anchors / MRUK so stations stay locked
    /// to the real room (and the real Balance Board / flight stick) across sessions.
    /// </summary>
    public class SpatialStationManager : MonoBehaviour
    {
        [Serializable]
        class SavedStation
        {
            public Vector3 position;
            public float yaw;
            public float radius;
        }

        public struct Station
        {
            public Vector3 localPosition; // relative to the arcade origin
            public float yaw;
            public float radius;
            public Quaternion Rotation => Quaternion.Euler(0, yaw, 0);
        }

        const string Prefix = "ViR.Station.";
        readonly Dictionary<string, List<Transform>> attached = new Dictionary<string, List<Transform>>();
        Transform origin;

        public void Init(Transform arcadeOrigin) => origin = arcadeOrigin;

        public Station Get(MachineConfig cfg)
        {
            string json = PlayerPrefs.GetString(Prefix + cfg.id, "");
            if (!string.IsNullOrEmpty(json))
            {
                var s = JsonUtility.FromJson<SavedStation>(json);
                if (s != null) return new Station { localPosition = s.position, yaw = s.yaw, radius = s.radius };
            }
            return new Station { localPosition = cfg.defaultPosition, yaw = cfg.defaultYaw, radius = cfg.activationRadius };
        }

        /// <summary>Transforms that should move whenever this station is recalibrated (cabinet, game environment).</summary>
        public void Attach(MachineConfig cfg, Transform t)
        {
            if (!attached.TryGetValue(cfg.id, out var list)) attached[cfg.id] = list = new List<Transform>();
            list.Add(t);
            Place(t, Get(cfg));
        }

        void Place(Transform t, Station s)
        {
            t.position = origin.TransformPoint(s.localPosition);
            t.rotation = origin.rotation * s.Rotation;
        }

        public void Save(MachineConfig cfg, Station s)
        {
            PlayerPrefs.SetString(Prefix + cfg.id, JsonUtility.ToJson(new SavedStation { position = s.localPosition, yaw = s.yaw, radius = s.radius }));
            PlayerPrefs.Save();
            if (attached.TryGetValue(cfg.id, out var list)) foreach (var t in list) Place(t, s);
        }

        /// <summary>
        /// Manual calibration: put the machine's "stand here" spot where the player is standing,
        /// with the machine in front of them.
        /// </summary>
        public void MoveToPlayer(MachineConfig cfg, Transform head, float standDistance = 0.75f)
        {
            Vector3 fwd = head.forward; fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            // The cabinet front (+Z local) faces the player; the stand point is standDistance in front of it.
            Vector3 headFloor = new Vector3(head.position.x, origin.position.y, head.position.z);
            Vector3 machinePos = headFloor + fwd * standDistance;
            float worldYaw = Quaternion.LookRotation(-fwd).eulerAngles.y;
            var s = Get(cfg);
            s.localPosition = origin.InverseTransformPoint(machinePos);
            s.yaw = worldYaw - origin.eulerAngles.y;
            Save(cfg, s);
        }

        public void ResetAll(IEnumerable<MachineConfig> machines)
        {
            foreach (var m in machines)
            {
                PlayerPrefs.DeleteKey(Prefix + m.id);
                if (attached.TryGetValue(m.id, out var list)) foreach (var t in list) Place(t, Get(m));
            }
            PlayerPrefs.Save();
        }
    }
}
