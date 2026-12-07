#!/usr/bin/env python3
"""Relay Wii Balance Boards from the M5StickC (USB serial) to the Quest headsets.

Each headset that wants a board asks for one (the arcade's start menu does this), and the relay hands
boards out first come, first served:
  * a free board: it's yours ("BOARD GRANT"), and from then on only your headset gets its readings;
  * every board already taken: "BOARD BUSY" (the headset says you need another board);
  * no board turned on: "BOARD NONE".
A board stays yours while your headset keeps asking (every second); quit or skip and it's free again.

Two ways to reach a headset; it uses whichever works:
  * Wi-Fi: UDP. Headsets ask on port 47813 (broadcast, or straight to this Mac once they've heard its
    hello), and the relay answers and streams to the headset's address. The relay also broadcasts a
    hello on port 47811 every second so headsets find it.
  * USB:   a TCP connection on port 47812, which `adb reverse` (run for you) makes reachable from the
    Quest as 127.0.0.1 while its cable is plugged in. Requests and readings go over that connection.

Lines (text, one per line):
  headset → relay:  "CLAIM <id>"   "RELEASE <id>"
  relay → headset:  "BOARD HELLO <boards on>"   "BOARD GRANT <id> <board number, 1..> <boards on>"
                    "BOARD BUSY <id> <boards on>"   "BOARD NONE <id>"
                    "BB <ms> <top_left> <top_right> <bottom_left> <bottom_right>"   (your board's readings)

  pip install pyserial            (in hardware/balance_board/.venv, see README)
  python board_relay.py           (autodetects the StickC)
  python board_relay.py --demo    (no hardware: one pretend board, someone marching; --demo 2 for two)
"""
import argparse
import glob
import json
import math
import shutil
import socket
import subprocess
import sys
import threading
import time

UDP_PORT = 47811      # headsets listen here
TCP_PORT = 47812      # USB (adb reverse)
CLAIM_PORT = 47813    # the relay listens here for Wi-Fi requests
CLAIM_TIMEOUT = 4.0   # a headset that stops asking for this long gives its board back
BOARD_TIMEOUT = 3.0   # a board with no readings for this long is off


def log(*args):
    print('[relay]', *args, file=sys.stderr, flush=True)


class Boards:
    """Who has which board. Pure bookkeeping (no sockets), so it can be tested."""

    def __init__(self):
        self.last_reading = {}   # board index -> time of its last reading
        self.owner = {}          # board index -> headset id
        self.last_claim = {}     # headset id -> time it last asked

    def reading(self, board, now):
        self.last_reading[board] = now

    def live(self, now):
        return sorted(b for b, t in self.last_reading.items() if now - t < BOARD_TIMEOUT)

    def expire(self, now):
        """Free boards whose headset stopped asking, or that turned off."""
        live = set(self.live(now))
        for board, who in list(self.owner.items()):
            if board not in live or now - self.last_claim.get(who, 0) > CLAIM_TIMEOUT:
                del self.owner[board]
                log(f'board {board + 1} is free again')

    def claim(self, who, now):
        """A headset asks for a board. Returns the reply line."""
        self.last_claim[who] = now
        self.expire(now)
        live = self.live(now)
        for board, owner in self.owner.items():
            if owner == who:
                return f'BOARD GRANT {who} {board + 1} {len(live)}'
        if not live:
            return f'BOARD NONE {who}'
        for board in live:
            if board not in self.owner:
                self.owner[board] = who
                log(f'board {board + 1} -> headset {who}')
                return f'BOARD GRANT {who} {board + 1} {len(live)}'
        return f'BOARD BUSY {who} {len(live)}'

    def release(self, who):
        self.last_claim.pop(who, None)
        for board, owner in list(self.owner.items()):
            if owner == who:
                del self.owner[board]
                log(f'board {board + 1} released by headset {who}')

    def owner_of(self, board):
        return self.owner.get(board)


class Relay:
    """The network side: answers requests and sends each board's readings to its headset."""

    def __init__(self, boards, hello_ips, wifi=False):
        self.boards = boards
        self.lock = threading.Lock()
        self.udp_addr = {}       # headset id -> (ip, port) it asked from over Wi-Fi
        self.tcp_conn = {}       # headset id -> its USB connection
        self.hello_ips = set(hello_ips) | ({'255.255.255.255'} if wifi else set())
        self.wifi = wifi
        self.udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.udp.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self.udp.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
        if wifi:  # normally the StickC hands out boards over its own Wi-Fi; the Mac only serves USB headsets
            self.udp.bind(('0.0.0.0', CLAIM_PORT))
            threading.Thread(target=self._udp_requests, daemon=True).start()
        server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        server.bind(('127.0.0.1', TCP_PORT))
        server.listen(8)
        threading.Thread(target=self._accept, args=(server,), daemon=True).start()
        threading.Thread(target=self._hello, daemon=True).start()

    def add_hello_ip(self, ip):
        with self.lock:
            self.hello_ips.add(ip)

    # ---- requests
    def handle(self, line, reply):
        parts = line.split()
        if len(parts) < 2:
            return
        who = parts[1][:40]
        with self.lock:
            if parts[0] == 'CLAIM':
                reply(who, self.boards.claim(who, time.time()))
            elif parts[0] == 'RELEASE':
                self.boards.release(who)

    def _udp_requests(self):
        while True:
            try:
                data, addr = self.udp.recvfrom(512)
            except OSError:
                continue
            for line in data.decode('ascii', errors='replace').splitlines():
                def reply(who, text, addr=addr):
                    self.udp_addr[who] = addr
                    self._send_udp(text, addr)
                self.handle(line, reply)

    def _accept(self, server):
        while True:
            conn, _ = server.accept()
            conn.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            log('a headset connected over USB')
            threading.Thread(target=self._tcp_requests, args=(conn,), daemon=True).start()

    def _tcp_requests(self, conn):
        buffer = b''
        try:
            while True:
                chunk = conn.recv(512)
                if not chunk:
                    break
                buffer += chunk
                while b'\n' in buffer:
                    line, buffer = buffer.split(b'\n', 1)
                    def reply(who, text):
                        self.tcp_conn[who] = conn
                        self._send_tcp(conn, text)
                    self.handle(line.decode('ascii', errors='replace'), reply)
        except OSError:
            pass
        with self.lock:
            for who, c in list(self.tcp_conn.items()):
                if c is conn:
                    del self.tcp_conn[who]
        log('a USB headset disconnected')

    # ---- sending
    def _send_udp(self, text, addr):
        try:
            self.udp.sendto((text + '\n').encode('ascii'), addr)
        except OSError:
            pass

    def _send_tcp(self, conn, text):
        try:
            conn.sendall((text + '\n').encode('ascii'))
        except OSError:
            pass

    def _hello(self):
        """Every second: tell headsets on the network where the relay is and how many boards are on."""
        while True:
            with self.lock:
                now = time.time()
                self.boards.expire(now)
                text = f'BOARD HELLO {len(self.boards.live(now))}'
                targets = [(ip, UDP_PORT) for ip in self.hello_ips] if self.wifi else []
                conns = list(self.tcp_conn.values())
            for t in targets:
                self._send_udp(text, t)
            for c in conns:
                self._send_tcp(c, text)
            time.sleep(1.0)

    def reading(self, board, line):
        with self.lock:
            self.boards.reading(board, time.time())
            who = self.boards.owner_of(board)
            addr = self.udp_addr.get(who) if who else None
            conn = self.tcp_conn.get(who) if who else None
        if addr:
            self._send_udp(line, addr)
        if conn:
            self._send_tcp(conn, line)


def watch_adb(relay):
    """Keep `adb reverse` set up and learn the Quest's Wi-Fi address, whenever a headset is plugged in."""
    adb = shutil.which('adb')
    if not adb:
        log('adb not found: Wi-Fi only')
        return
    known = set()
    while True:
        try:
            devices = [l.split()[0] for l in subprocess.run([adb, 'devices'], capture_output=True, text=True, timeout=5).stdout.splitlines()[1:]
                       if l.strip().endswith('device')]
            for serial in devices:
                subprocess.run([adb, '-s', serial, 'reverse', f'tcp:{TCP_PORT}', f'tcp:{TCP_PORT}'], capture_output=True, timeout=5)
                out = subprocess.run([adb, '-s', serial, 'shell', 'ip', '-f', 'inet', 'addr', 'show', 'wlan0'],
                                     capture_output=True, text=True, timeout=5).stdout
                for word in out.split():
                    if '/' in word and word[0].isdigit():
                        ip = word.split('/')[0]
                        if ip not in known:
                            known.add(ip)
                            relay.add_hello_ip(ip)
                            log(f'Quest {serial} on Wi-Fi at {ip} (and USB)')
        except (OSError, subprocess.SubprocessError):
            pass
        time.sleep(5)


def serial_lines(port, reset_pairing):
    import serial
    with serial.Serial(port, 115200, timeout=1) as connection:
        if reset_pairing:
            connection.write(b'r')
        log("press the red SYNC button in each board's battery compartment")
        while True:
            yield connection.readline().decode('utf-8', errors='replace').strip()


def demo_lines(count):
    """Pretend boards: someone stepping on, marching, leaning right, hopping, stepping off... forever."""
    start = time.time()
    while True:
        t = time.time() - start
        for board in range(count):
            phase = (t + board * 7) % 20
            if phase < 2:
                corners = [2, 2, 2, 2]
            else:
                w = 1800.0
                x = 0.35 * math.sin(2 * math.pi * 1.8 * t) if phase < 16 else 0
                x += 0.25 if 10 < phase < 14 else 0
                y = 0.3 if 6 < phase < 9 else 0
                if 15 < phase < 15.25:
                    w = 0
                left, right = w * (1 - x) / 2, w * (1 + x) / 2
                corners = [left * (1 + y) / 2, right * (1 + y) / 2, left * (1 - y) / 2, right * (1 - y) / 2]
            yield json.dumps({'type': 'balance', 'board': board, 'ms': int(t * 1000), 'top_left': corners[0],
                              'top_right': corners[1], 'bottom_left': corners[2], 'bottom_right': corners[3]})
        time.sleep(0.01)


def self_test():
    """Checks the first-come-first-served rules (no network)."""
    b, now = Boards(), 100.0
    assert b.claim('A', now) == 'BOARD NONE A'
    b.reading(0, now)
    assert b.claim('A', now) == 'BOARD GRANT A 1 1'
    assert b.claim('B', now) == 'BOARD BUSY B 1', 'one board, second headset: busy'
    assert b.claim('A', now + 1) == 'BOARD GRANT A 1 1', 'asking again keeps it'
    b.reading(1, now + 1)
    assert b.claim('B', now + 1) == 'BOARD GRANT B 2 2', 'a second board goes to the second headset'
    b.release('A')
    assert b.owner_of(0) is None
    b.reading(0, now + 2); b.reading(1, now + 2)
    assert b.claim('C', now + 2) == 'BOARD GRANT C 1 2'
    b.reading(0, now + 9); b.reading(1, now + 9)
    b.claim('C', now + 9)
    b.expire(now + 9)
    assert b.owner_of(1) is None, 'B stopped asking: its board is free'
    assert b.owner_of(0) == 'C'
    b.reading(1, now + 20)
    b.expire(now + 20)
    assert b.owner_of(0) is None, 'board 1 turned off: free'
    print('self-test passed')


def m5_event(sample, known):
    """The StickC's own log: boards connecting / disconnecting, and how many it has. Returns the count."""
    event, boards = sample['event'], sample.get('boards')
    board = sample.get('board', -1)
    name = f'board {board + 1}' if isinstance(board, int) and board >= 0 else 'a board'
    total = f' ({boards} board{"" if boards == 1 else "s"} connected)' if boards is not None else ''
    if event == 'ready':
        log('M5 stick ready: press the red SYNC button in a board\'s battery compartment to pair it')
    elif event == 'connected':
        if sample.get('balance_board') is False:
            log(f'M5: a controller that is not a balance board connected in slot {board + 1}{total}')
        else:
            log(f'M5: {name} CONNECTED{total}')
    elif event == 'disconnected':
        log(f'M5: {name} disconnected{total}')
    elif event == 'claimed':
        log(f"M5: {name} -> headset {sample.get('headset')} over Wi-Fi ({sample.get('ip')})")
    elif event == 'released':
        log(f"M5: {name} free again ({sample.get('why')})")
    elif event == 'pairing':
        log('M5: looking for new boards (press SYNC on one)' if sample.get('on') else 'M5: stopped looking for new boards (button A to pair another)')
    elif event == 'wifi':
        n = sample.get('devices', 0)
        log(f"M5 Wi-Fi {sample.get('name', '')}: {n} device{'' if n == 1 else 's'} joined" + (f" (M5 at {sample['ip']})" if 'ip' in sample else ''))
        return known
    elif event == 'status':
        if boards != known:
            log(f'M5: {boards} board{"" if boards == 1 else "s"} connected')
    else:
        log(f'M5: {event}')
    return boards if boards is not None else known


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--port', help='StickC serial port (autodetected if there is one)')
    parser.add_argument('--quest', action='append', default=[], help='Quest Wi-Fi address (repeatable; optional)')
    parser.add_argument('--reset-pairing', action='store_true', help='forget the paired boards, then press SYNC')
    parser.add_argument('--flip', action='store_true', help='swap toes/heels and left/right (board turned round)')
    parser.add_argument('--demo', nargs='?', type=int, const=1, default=0, metavar='BOARDS',
                        help='no hardware: pretend board(s) with someone marching')
    parser.add_argument('--wifi', action='store_true',
                        help='also hand out boards over Wi-Fi from the Mac (old firmware without its own Wi-Fi)')
    parser.add_argument('--self-test', action='store_true', help='check the board hand-out rules and exit')
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return

    if args.demo:
        lines = demo_lines(args.demo)
    else:
        try:
            import serial  # noqa: F401
        except ImportError:
            parser.error('Install pyserial in a virtual environment: pip install pyserial')
        port = args.port
        if not port:
            ports = glob.glob('/dev/cu.usbserial-*')
            if len(ports) != 1:
                parser.error('Plug in the StickC (or give --port); found: ' + (', '.join(ports) or 'nothing'))
            port = ports[0]
        lines = serial_lines(port, args.reset_pairing)

    relay = Relay(Boards(), args.quest, args.wifi)
    threading.Thread(target=watch_adb, args=(relay,), daemon=True).start()
    log(f'ready: USB headsets on TCP {TCP_PORT}' + (f', Wi-Fi on UDP {CLAIM_PORT}' if args.wifi else
        ' (Wi-Fi headsets get boards straight from the StickC)') + '. Ctrl-C to stop.')

    count, last_report, m5_count = 0, time.time(), None
    try:
        for line in lines:
            try:
                sample = json.loads(line)
            except ValueError:
                if line:
                    log(line)
                continue
            if sample.get('event'):
                m5_count = m5_event(sample, m5_count)
                continue
            if sample.get('type') != 'balance':
                continue
            board = int(sample.get('board', 0))
            tl, tr, bl, br = (float(sample[k]) for k in ('top_left', 'top_right', 'bottom_left', 'bottom_right'))
            if args.flip:
                tl, tr, bl, br = br, bl, tr, tl
            relay.reading(board, f"BB {sample.get('ms', 0)} {tl:.1f} {tr:.1f} {bl:.1f} {br:.1f}")
            count += 1
            now = time.time()
            if now - last_report > 2:
                with relay.lock:
                    live = relay.boards.live(now)
                    owners = ', '.join(f'board {b + 1}: ' + (relay.boards.owner_of(b) or 'free') for b in live)
                log(f'{count / (now - last_report):.0f} readings/s  ({owners or "no boards"})')
                count, last_report = 0, now
    except KeyboardInterrupt:
        return
    except Exception as exc:  # serial unplugged etc.
        parser.exit(1, f'[relay] stopped: {exc}\n')


if __name__ == '__main__':
    main()
