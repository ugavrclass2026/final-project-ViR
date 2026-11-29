using System;
using System.Net;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using ViR.AirHockey;

namespace ViR.Tests
{
    /// <summary>Two AirHockeyNet endpoints on this machine (loopback), standing in for two headsets.</summary>
    public class AirHockeyNetTests
    {
        static bool Pump(Func<bool> done, AirHockeyNet a, AirHockeyNet b, float seconds = 3f)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until)
            {
                a.Update();
                b.Update();
                if (done()) return true;
                Thread.Sleep(5);
            }
            return false;
        }

        [Test]
        public void ClientJoinsStreamsStateAndDeliversEvents()
        {
            const int port = 47901;
            using var host = new AirHockeyNet(host: true, port: port);
            using var client = new AirHockeyNet(host: false);
            bool hostSawJoin = false, clientSawWelcome = false;
            host.PeerJoined += () => hostSawJoin = true;
            client.PeerJoined += () => clientSawWelcome = true;

            client.Connect(new IPEndPoint(IPAddress.Loopback, port));
            Assert.IsTrue(Pump(() => hostSawJoin && clientSawWelcome, host, client), "handshake");

            // Unreliable state: mallet + puck with a contact
            AirHockeyNet.StateMsg got = default;
            bool gotState = false;
            host.StateReceived += s => { got = s; gotState = true; };
            client.SendState(new AirHockeyNet.StateMsg
            {
                malletPos = new Vector2(0.1f, 0.5f), malletVel = new Vector2(1f, -2f), malletOnTable = true,
                hasPuck = true, puck = new PuckState { position = new Vector2(-0.2f, 0.3f), velocity = new Vector2(3f, 1f), spin = 4f },
                puckSeq = 7, contactSeq = 3, contactKind = ContactKind.Mallet, contactSpeed = 2.5f, contactPoint = new Vector2(0.05f, 0.4f),
            });
            Assert.IsTrue(Pump(() => gotState, host, client), "state arrives");
            Assert.AreEqual(new Vector2(0.1f, 0.5f), got.malletPos);
            Assert.IsTrue(got.hasPuck);
            Assert.AreEqual(new Vector2(3f, 1f), got.puck.velocity);
            Assert.AreEqual(4f, got.puck.spin);
            Assert.AreEqual(7, got.puckSeq);
            Assert.AreEqual(ContactKind.Mallet, got.contactKind);
            Assert.AreEqual(2.5f, got.contactSpeed);

            // Reliable event, delivered exactly once even though it may be resent
            int goals = 0;
            AirHockeyNet.EventMsg goal = default;
            client.EventReceived += e => { goals++; goal = e; };
            host.SendEvent(AirHockeyNet.EventKind.Goal, (byte)Side.B, 3, 2);
            Assert.IsTrue(Pump(() => goals > 0, host, client), "event arrives");
            Pump(() => false, host, client, 0.4f); // give resends a chance to (wrongly) duplicate
            Assert.AreEqual(1, goals);
            Assert.AreEqual(AirHockeyNet.EventKind.Goal, goal.kind);
            Assert.AreEqual((byte)Side.B, goal.a);
            Assert.AreEqual(3, goal.b);
            Assert.AreEqual(2, goal.c);

            // Unreliable data channel (ZAP-A-ZORB versus board)
            byte gotChannel = 0;
            byte[] gotData = null;
            host.DataReceived += (ch, d) => { gotChannel = ch; gotData = d; };
            client.SendData(1, new byte[] { 9, 8, 7, 6, 5 });
            Assert.IsTrue(Pump(() => gotData != null, host, client), "data arrives");
            Assert.AreEqual(1, gotChannel);
            CollectionAssert.AreEqual(new byte[] { 9, 8, 7, 6, 5 }, gotData);
        }
    }
}
