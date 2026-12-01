// Editor-only integration check; run in a disposable Unity project.
using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class AvatarRigSmokeTest
{
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static Transform Find(GameObject root, string name) => root.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
    static void Tick(AvatarVRTracking rig) => typeof(AvatarVRTracking).GetMethod("LateUpdate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(rig, null);
    public static void Run()
    {
        try
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Avatar/avatar-player-rigged.fbx");
            Check(prefab, "FBX did not import");
            var owner = new GameObject("PlayerAvatar");
            var model = UnityEngine.Object.Instantiate(prefab, owner.transform);
            Check(model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length == 70, "Missing skinned parts");
            Check(owner.GetComponentsInChildren<Transform>(true).Count(t => t.name.StartsWith("VR_")) == 20, "Missing bones");
            var appearance = owner.AddComponent<AvatarAppearance>(); appearance.Apply();
            var floor = new GameObject("Floor").transform;
            var camera = new GameObject("Headset").transform; camera.position = new Vector3(0, 1.65f, 0);
            var left = new GameObject("LeftController").transform;
            var right = new GameObject("RightController").transform;
            var driver = owner.AddComponent<AvatarVRTracking>();
            driver.headset = camera; driver.leftController = left; driver.rightController = right; driver.floorOrigin = floor;
            driver.bodyTurnSpeed = 0; driver.Bind(); driver.Calibrate();
            Transform lhand = Find(owner, "VR_LeftHand"), rhand = Find(owner, "VR_RightHand"), head = Find(owner, "VR_Head");
            left.position = lhand.position + new Vector3(0, .12f, .08f);
            right.position = rhand.position + new Vector3(0, .10f, .06f);
            Tick(driver);
            Check(Vector3.Distance(lhand.position, left.position) < .005f, "Left IK missed reachable controller");
            Check(Vector3.Distance(rhand.position, right.position) < .005f, "Right IK missed reachable controller");
            Check(Vector3.Distance(head.position, camera.TransformPoint(driver.headPositionOffset)) < .001f, "Head does not track");
            Vector3 leftFoot = Find(owner, "VR_LeftFoot").position;
            camera.position -= Vector3.up * .20f; Tick(driver);
            Check(Vector3.Distance(leftFoot, Find(owner, "VR_LeftFoot").position) < .005f, "Crouch moved planted foot");
            Check(Vector3.Distance(head.position, camera.TransformPoint(driver.headPositionOffset)) < .001f, "Crouched head does not track");
            for (int i = 0; i < 6; i++)
            {
                appearance.SetHairstyle(i);
                var enabled = owner.GetComponentsInChildren<Renderer>(true).Where(r => r.name.StartsWith("HairPart_") && r.gameObject.activeInHierarchy).ToArray();
                Check(i == 5 ? enabled.Length == 0 : enabled.Length > 0, "Hair option failed " + i);
                Check(enabled.All(r => r.name.StartsWith("HairPart_" + ((AvatarAppearance.Hairstyle)i) + "_")), "Wrong hair visible");
            }
            appearance.SetShirt((int)AvatarAppearance.Shirt.Coral);
            var sleeve = Find(owner, "Imported_arms_shirt").GetComponent<Renderer>();
            var torso = Find(owner, "Imported_torso_shirt").GetComponent<Renderer>();
            var a = new MaterialPropertyBlock(); var b = new MaterialPropertyBlock();
            sleeve.GetPropertyBlock(a, 0); torso.GetPropertyBlock(b, 0);
            Check(a.GetColor("_BaseColor") == b.GetColor("_BaseColor"), "Sleeve/torso tint mismatch");
            left.position += new Vector3(-10, 10, 10); Tick(driver);
            Check(float.IsFinite(lhand.position.x), "Unreachable controller produced invalid pose");
            Check(Vector3.Distance(Find(owner, "VR_LeftUpperArm").position, lhand.position) < 1, "Arm stretched beyond natural reach");
            driver.leftController = null; driver.rightController = null; Tick(driver);
            Check(owner.GetComponentsInChildren<Renderer>(true).Where(r => r.name.StartsWith("HeadPart_")).All(r => r.shadowCastingMode == ShadowCastingMode.ShadowsOnly), "Local head hiding failed");
            typeof(AvatarVRTracking).GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(driver, null);
            Check(owner.GetComponentsInChildren<Renderer>(true).Where(r => r.name.StartsWith("HeadPart_")).All(r => r.shadowCastingMode != ShadowCastingMode.ShadowsOnly), "Head visibility was not restored");
            string[] args = Environment.GetCommandLineArgs();
            int outputIndex = Array.IndexOf(args, "-avatarOutput");
            if (outputIndex >= 0 && outputIndex + 1 < args.Length)
            {
                // Save a reusable prefab, without simulated tracking references or calibration.
                driver.skeleton.localScale = Vector3.one;
                owner.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                driver.headset = null; driver.leftController = null; driver.rightController = null; driver.floorOrigin = null;
                driver.bodyTurnSpeed = 8;
                appearance.skin = AvatarAppearance.Skin.Peach;
                appearance.hair = AvatarAppearance.Hair.Espresso;
                appearance.eyes = AvatarAppearance.Eyes.Brown;
                appearance.shirt = AvatarAppearance.Shirt.Forest;
                appearance.hairstyle = AvatarAppearance.Hairstyle.sweep;
                appearance.height = 100; appearance.Apply();
                PrefabUtility.SaveAsPrefabAsset(owner, "Assets/Avatar/VRPlayerAvatar.prefab");
                AssetDatabase.SaveAssets();
                AssetDatabase.ExportPackage("Assets/Avatar", System.IO.Path.Combine(args[outputIndex + 1], "VRPlayerAvatar.unitypackage"), ExportPackageOptions.Recurse | ExportPackageOptions.IncludeDependencies);
            }
            Debug.Log("AVATAR_RIG_SMOKE_TEST_PASSED: FBX skin/bones, head tracking, two-hand IK, crouch feet, six hairstyles, sleeve tint, unreachable targets, missing controllers, local head visibility.");
            EditorApplication.Exit(0);
        }
        catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
    }
}
