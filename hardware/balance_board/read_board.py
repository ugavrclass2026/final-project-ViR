#!/usr/bin/env python3
"""Display newline-delimited JSON from the StickC; pip install pyserial first."""
import argparse
import glob
import json
import sys


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--port', help='USB serial port (autodetected if unique)')
    parser.add_argument('--reset-pairing', action='store_true')
    args = parser.parse_args()
    try:
        import serial
    except ImportError:
        parser.error('Install pyserial in a virtual environment: pip install pyserial')
    ports = glob.glob('/dev/cu.usbserial-*')
    port = args.port
    if not port:
        if len(ports) != 1:
            parser.error('Specify --port; found: ' + ', '.join(ports))
        port = ports[0]
    try:
        with serial.Serial(port, 115200, timeout=1) as connection:
            if args.reset_pairing:
                connection.write(b'r')
            print('Press the red SYNC button inside the board battery compartment.', file=sys.stderr)
            while True:
                line = connection.readline().decode('utf-8', errors='replace').strip()
                try:
                    sample = json.loads(line)
                except ValueError:
                    if line:
                        print(line, file=sys.stderr)
                    continue
                print(json.dumps(sample), flush=True)
    except KeyboardInterrupt:
        return
    except serial.SerialException as exc:
        parser.exit(1, f'Serial connection failed: {exc}\n')


if __name__ == '__main__':
    main()
