using NUnit.Framework;
using UnityEngine;

namespace ViR.Tests
{
    /// <summary>The avatar wire format (poses and looks sent between headsets) and the appearance JSON.</summary>
    public class AvatarSyncTests
    {
        [Test]
        public void PoseRoundTripsWithBothHands()
        {
            var p = new PlayerAvatars.AvatarPose
            {
                head = new Vector3(0.1f, 1.62f, -2.3f), headRot = Quaternion.Euler(10, 170, -3),
                left = new Vector3(-0.3f, 1.1f, -2.0f), leftRot = Quaternion.Euler(0, 90, 45), leftTracked = true,
                right = new Vector3(0.35f, 1.2f, -2.1f), rightRot = Quaternion.Euler(-20, 10, 0), rightTracked = true,
            };
            Assert.IsTrue(PlayerAvatars.TryDecodePose(PlayerAvatars.EncodePose(p), out var q));
            Assert.AreEqual(p.head, q.head);
            Assert.AreEqual(p.left, q.left);
            Assert.AreEqual(p.right, q.right);
            Assert.Less(Quaternion.Angle(p.headRot, q.headRot), 0.01f);
            Assert.Less(Quaternion.Angle(p.leftRot, q.leftRot), 0.01f);
            Assert.IsTrue(q.leftTracked && q.rightTracked);
        }

        [Test]
        public void PoseWithoutHandsIsSmallAndKeepsFlags()
        {
            var p = new PlayerAvatars.AvatarPose { head = Vector3.up * 1.5f, headRot = Quaternion.identity, rightTracked = true, right = Vector3.one, rightRot = Quaternion.identity };
            byte[] data = PlayerAvatars.EncodePose(p);
            Assert.AreEqual(2 + 28 + 28, data.Length);
            Assert.IsTrue(PlayerAvatars.TryDecodePose(data, out var q));
            Assert.IsFalse(q.leftTracked);
            Assert.IsTrue(q.rightTracked);
            Assert.AreEqual(Vector3.one, q.right);
        }

        [Test]
        public void TruncatedOrForeignPacketsAreRejected()
        {
            byte[] data = PlayerAvatars.EncodePose(new PlayerAvatars.AvatarPose { headRot = Quaternion.identity, leftTracked = true, leftRot = Quaternion.identity });
            Assert.IsFalse(PlayerAvatars.TryDecodePose(new byte[] { 1, 1, 0, 0 }, out _));
            var cut = new byte[data.Length - 3];
            System.Array.Copy(data, cut, cut.Length);
            Assert.IsFalse(PlayerAvatars.TryDecodePose(cut, out _));
            data[0] = 99;
            Assert.IsFalse(PlayerAvatars.TryDecodePose(data, out _));
            Assert.IsFalse(PlayerAvatars.TryDecodeLook(new byte[] { 1 }, out _, out _));
        }

        [Test]
        public void LookRoundTripsAndClampsBadScale()
        {
            const string json = "{\"version\":1,\"skin\":\"Tan\",\"hair\":\"Blond\",\"eyes\":\"Green\",\"shirt\":\"Gold\",\"hairstyle\":\"bun\",\"height\":110}";
            Assert.IsTrue(PlayerAvatars.TryDecodeLook(PlayerAvatars.EncodeLook(json, 1.07f), out var got, out float scale));
            Assert.AreEqual(json, got);
            Assert.AreEqual(1.07f, scale, 1e-6f);
            Assert.IsTrue(PlayerAvatars.TryDecodeLook(PlayerAvatars.EncodeLook(json, float.NaN), out _, out scale));
            Assert.AreEqual(1f, scale);
        }

        [Test]
        public void OldLooksWithoutAccessoryStillLoad()
        {
            var a = new GameObject("A").AddComponent<AvatarAppearance>();
            try
            {
                a.Wear(AvatarAppearance.Accessory.bow, true);
                a.ImportSettings("{\"version\":1,\"skin\":\"Tan\",\"hair\":\"Blond\",\"eyes\":\"Green\",\"shirt\":\"Gold\",\"hairstyle\":\"bun\",\"height\":100}");
                Assert.AreEqual(AvatarAppearance.Hairstyle.bun, a.hairstyle);
                Assert.AreEqual(0, a.accessories);
                // a look saved with the old single "accessory" field still loads it
                a.ImportSettings("{\"version\":1,\"skin\":\"Tan\",\"hair\":\"Blond\",\"eyes\":\"Green\",\"shirt\":\"Gold\",\"hairstyle\":\"bun\",\"accessory\":\"bow\",\"height\":100}");
                Assert.IsTrue(a.Has(AvatarAppearance.Accessory.bow));
            }
            finally { Object.DestroyImmediate(a.gameObject); }
        }

        [Test]
        public void GlassesAndSunglassesReplaceEachOther()
        {
            var a = new GameObject("A").AddComponent<AvatarAppearance>();
            try
            {
                a.Wear(AvatarAppearance.Accessory.glasses, true);
                a.Wear(AvatarAppearance.Accessory.bow, true);
                a.Wear(AvatarAppearance.Accessory.sunglasses, true);
                Assert.IsFalse(a.Has(AvatarAppearance.Accessory.glasses));
                Assert.IsTrue(a.Has(AvatarAppearance.Accessory.sunglasses) && a.Has(AvatarAppearance.Accessory.bow));
                a.Wear(AvatarAppearance.Accessory.bow, false);
                Assert.IsFalse(a.Has(AvatarAppearance.Accessory.bow));
            }
            finally { Object.DestroyImmediate(a.gameObject); }
        }

        [Test]
        public void AppearanceSettingsRoundTrip()
        {
            var a = new GameObject("A").AddComponent<AvatarAppearance>();
            var b = new GameObject("B").AddComponent<AvatarAppearance>();
            try
            {
                a.skin = AvatarAppearance.Skin.Deep;
                a.hair = AvatarAppearance.Hair.Silver;
                a.hairstyle = AvatarAppearance.Hairstyle.none;
                a.eyes = AvatarAppearance.Eyes.Blue;
                a.shirt = AvatarAppearance.Shirt.Plum;
                a.height = 112;
                a.Wear(AvatarAppearance.Accessory.sunglasses, true);
                a.Wear(AvatarAppearance.Accessory.partyhat, true);
                a.Wear(AvatarAppearance.Accessory.headband, true);
                b.ImportSettings(a.ExportSettings());
                Assert.AreEqual(a.accessories, b.accessories);
                Assert.IsTrue(b.Has(AvatarAppearance.Accessory.sunglasses) && b.Has(AvatarAppearance.Accessory.partyhat) && b.Has(AvatarAppearance.Accessory.headband));
                Assert.AreEqual(a.skin, b.skin);
                Assert.AreEqual(a.hair, b.hair);
                Assert.AreEqual(a.hairstyle, b.hairstyle);
                Assert.AreEqual(a.eyes, b.eyes);
                Assert.AreEqual(a.shirt, b.shirt);
                Assert.AreEqual(112, b.height);
            }
            finally
            {
                Object.DestroyImmediate(a.gameObject);
                Object.DestroyImmediate(b.gameObject);
            }
        }
    }
}
