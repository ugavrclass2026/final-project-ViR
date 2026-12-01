#!/usr/bin/env python3
"""
Stand-in second player for the ViR Arcade link, run on your Mac.

It speaks the same UDP protocol as AirHockeyNet.cs, so a Quest running the arcade
sees it as a friend who joined. Use it to check the link over your real Wi-Fi with
only one headset.

  Tools/arcade.sh peer               # find the Quest's Wi-Fi beacon and join it
  Tools/arcade.sh peer --host        # be the host; the Quest joins the Mac
  Tools/arcade.sh peer --connect IP  # join a Quest at a known address
  Tools/arcade.sh peer --selftest    # host + joiner on this Mac (no headset)

While connected, type a command and press Return:
  n / p     move the shared track to the next / previous game
  play      press PLAY (both enter the selected game)
  exit      go back to the arcade
  q         leave
"""
import argparse, select, socket, struct, sys, threading, time

GAME_PORT, BEACON_PORT, PROTOCOL = 47777, 47778, 5
HELLO, WELCOME, STATE, EVENT, ACK, PING, PONG, BYE, DATA = range(1, 10)
EVENTS = {1: "Countdown", 2: "Goal", 3: "Serve", 4: "GameOver", 5: "Rematch", 6: "Leave",
          10: "TrackSelect", 11: "Play", 12: "ExitToArcade", 13: "ZorbStart"}
GAMES = ["Air Hockey", "ZAP-A-ZORB", "Dance", "Claw"]
TIMEOUT = 4.0


def local_address():
    try:
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        s.connect(("10.255.255.255", 1))
        return s.getsockname()[0]
    except OSError:
        return "127.0.0.1"


class Peer:
    def __init__(self, host, name, port=GAME_PORT):
        self.host, self.name = host, name
        self.sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.sock.bind(("0.0.0.0", port if host else 0))
        self.sock.settimeout(0.05)
        self.peer = None
        self.last_heard = -100.0
        self.connected_once = False
        self.next_id = 1
        self.unacked = {}       # id -> (bytes, sent_at)
        self.seen = set()
        self.rtt = None
        self.selected = 0
        self.counts = {"state": 0, "data": 0}
        self.events = []        # received (name, a, b, c)
        self.t0 = time.monotonic()
        self.last_ping = self.last_beacon = 0.0

    def now(self):
        return time.monotonic() - self.t0

    @property
    def connected(self):
        return self.peer is not None and self.now() - self.last_heard < TIMEOUT

    def log(self, msg):
        print(f"[{self.name} {self.now():6.1f}s] {msg}", flush=True)

    def send(self, data):
        if self.peer:
            try:
                self.sock.sendto(data, self.peer)
            except OSError as e:
                self.log(f"send failed: {e}")

    def connect(self, addr):
        self.peer = addr
        self.send(bytes([HELLO, PROTOCOL]))

    def send_event(self, kind, a=0, b=0, c=0):
        eid = self.next_id
        self.next_id += 1
        pkt = struct.pack("<BHBBBB", EVENT, eid, kind, a, b, c)
        self.unacked[eid] = (pkt, self.now())
        self.send(pkt)
        self.log(f"→ sent {EVENTS.get(kind, kind)} {a}")

    def joined(self):
        self.connected_once = True
        self.log(f"✓ CONNECTED to {self.peer[0]}:{self.peer[1]}")

    def handle(self, data, frm):
        if not data:
            return
        kind = data[0]
        if kind == HELLO:
            if not self.host or len(data) < 2:
                return
            if data[1] != PROTOCOL:
                self.log(f"✗ {frm[0]} speaks protocol {data[1]}, this tool speaks {PROTOCOL} (rebuild the APK?)")
                return
            fresh = self.peer != frm or not self.connected
            self.peer, self.last_heard = frm, self.now()
            self.send(bytes([WELCOME]))
            if fresh:
                self.joined()
            return
        if self.peer is None or frm[0] != self.peer[0]:
            return
        was = self.connected
        self.last_heard = self.now()
        if kind == WELCOME:
            if not was:
                self.joined()
        elif kind == STATE:
            self.counts["state"] += 1
        elif kind == EVENT and len(data) >= 7:
            eid, k, a, b, c = struct.unpack("<HBBBB", data[1:7])
            self.send(struct.pack("<BH", ACK, eid))
            if eid not in self.seen:
                self.seen.add(eid)
                self.events.append((EVENTS.get(k, k), a, b, c))
                extra = f" → {GAMES[a]}" if k in (10, 11) and a < len(GAMES) else ""
                if k == 10:
                    self.selected = a
                self.log(f"← {EVENTS.get(k, k)} {a} {b} {c}{extra}")
        elif kind == ACK and len(data) >= 3:
            self.unacked.pop(struct.unpack("<H", data[1:3])[0], None)
        elif kind == PING and len(data) >= 5:
            self.send(bytes([PONG]) + data[1:5])
        elif kind == PONG and len(data) >= 5:
            rtt = self.now() - struct.unpack("<f", data[1:5])[0]
            if 0 <= rtt < 2:
                self.rtt = rtt if self.rtt is None else self.rtt * 0.8 + rtt * 0.2
        elif kind == DATA:
            self.counts["data"] += 1
        elif kind == BYE:
            self.last_heard = -100.0
            self.log("← friend left (Bye)")

    def pump(self):
        while True:
            try:
                data, frm = self.sock.recvfrom(2048)
            except (socket.timeout, BlockingIOError):
                break
            except OSError:
                return
            self.handle(data, frm)
        t = self.now()
        if self.host and self.peer is None and t - self.last_beacon > 1.0:
            self.last_beacon = t
            try:
                b = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                b.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
                port = self.sock.getsockname()[1]
                b.sendto(bytes([ord("V"), ord("I"), ord("R"), PROTOCOL, port >> 8, port & 255]),
                         ("255.255.255.255", BEACON_PORT))
                b.close()
            except OSError as e:
                self.log(f"beacon failed: {e}")
        if self.peer is None:
            return
        if t - self.last_ping > 0.5:
            self.last_ping = t
            if not self.host and not self.connected:
                self.connect(self.peer)
            else:
                self.send(struct.pack("<Bf", PING, t))
        for eid, (pkt, sent) in list(self.unacked.items()):
            if t - sent > 0.15:
                self.unacked[eid] = (pkt, t)
                self.send(pkt)

    def close(self):
        if self.peer:
            self.send(bytes([BYE]))
        self.sock.close()


def find_beacon(seconds, me):
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    if hasattr(socket, "SO_REUSEPORT"):
        s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEPORT, 1)
    s.bind(("0.0.0.0", BEACON_PORT))
    s.settimeout(0.5)
    end = time.monotonic() + seconds
    try:
        while time.monotonic() < end:
            try:
                d, frm = s.recvfrom(64)
            except socket.timeout:
                continue
            if len(d) >= 6 and d[:3] == b"VIR" and frm[0] != me:
                if d[3] != PROTOCOL:
                    print(f"✗ found a ViR arcade at {frm[0]} but it speaks protocol {d[3]} (this tool: {PROTOCOL})")
                    continue
                return (frm[0], (d[4] << 8) | d[5])
    finally:
        s.close()
    return None


def interactive(p, seconds):
    p.log("type n / p / play / exit / q and press Return")
    end = time.monotonic() + seconds if seconds else None
    last_report = 0.0
    lost_reported = False
    stdin_open = True
    while end is None or time.monotonic() < end:
        p.pump()
        if p.connected_once and not p.connected and not lost_reported:
            p.log("✗ connection lost (nothing heard for 4 s)")
            lost_reported = True
        if p.connected:
            lost_reported = False
        if p.connected and p.now() - last_report > 5:
            last_report = p.now()
            rtt = f"{p.rtt * 1000:.0f} ms" if p.rtt is not None else "?"
            p.log(f"link OK · round trip {rtt} · game packets {p.counts['state']} state / {p.counts['data']} data")
        if stdin_open and select.select([sys.stdin], [], [], 0)[0]:
            line = sys.stdin.readline()
            if not line:  # no keyboard (e.g. piped): keep running until --seconds
                stdin_open = False
                if not seconds:
                    break
                continue
            cmd = line.strip().lower()
            if cmd in ("q", "quit"):
                break
            if not p.connected:
                p.log("not connected yet")
            elif cmd in ("n", "p"):
                p.selected = (p.selected + (1 if cmd == "n" else -1)) % len(GAMES)
                p.send_event(10, p.selected)
            elif cmd == "play":
                p.send_event(11, p.selected)
            elif cmd == "exit":
                p.send_event(12)
            elif cmd:
                p.log("commands: n, p, play, exit, q")


def selftest():
    host, client = Peer(True, "host", port=0), Peer(False, "joiner")
    client.connect(("127.0.0.1", host.sock.getsockname()[1]))
    stop = time.monotonic() + 3
    sent = False
    while time.monotonic() < stop:
        host.pump(); client.pump()
        if client.connected and host.connected and not sent:
            client.send_event(10, 1); client.send_event(11, 1); host.send_event(12)
            sent = True
    ok = (host.connected and client.connected and [e[0] for e in host.events] == ["TrackSelect", "Play"]
          and [e[0] for e in client.events] == ["ExitToArcade"] and not host.unacked and not client.unacked
          and client.rtt is not None)
    host.close(); client.close()
    print("✓ selftest passed: connect, events, acks and pings work" if ok else "✗ selftest failed")
    return 0 if ok else 1


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--host", action="store_true", help="be the host; the Quest joins you")
    ap.add_argument("--connect", metavar="IP[:PORT]", help="join a Quest at this address")
    ap.add_argument("--search", type=float, default=30, help="seconds to look for the Quest's beacon (default 30)")
    ap.add_argument("--seconds", type=float, default=0, help="stop after this long (default: run until q)")
    ap.add_argument("--selftest", action="store_true", help="host + joiner on this Mac, no headset")
    args = ap.parse_args()
    if args.selftest:
        return selftest()

    me = local_address()
    print(f"This Mac is {me}. The Quest must be on the same Wi-Fi.")
    if args.host:
        p = Peer(True, "mac-host")
        p.log(f"hosting on port {GAME_PORT}, broadcasting a beacon. Open the arcade on the Quest now.")
    else:
        if args.connect:
            ip, _, port = args.connect.partition(":")
            addr = (ip, int(port or GAME_PORT))
        else:
            print(f"Looking for the Quest's arcade beacon for {args.search:.0f} s "
                  "(open the arcade on the Quest and wait until it says Solo)…", flush=True)
            addr = find_beacon(args.search, me)
            if addr is None:
                print("✗ No arcade beacon heard. Is the arcade open and showing 'Solo'? Same Wi-Fi? "
                      "Some school networks block devices from seeing each other; try a phone hotspot, "
                      "or use --host / --connect <Quest IP>.")
                return 1
            print(f"Found the arcade at {addr[0]}:{addr[1]}")
        p = Peer(False, "mac")
        p.connect(addr)
    try:
        interactive(p, args.seconds)
    except KeyboardInterrupt:
        pass
    finally:
        ok = p.connected_once
        p.close()
    print("✓ link worked" if ok else "✗ never connected")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
