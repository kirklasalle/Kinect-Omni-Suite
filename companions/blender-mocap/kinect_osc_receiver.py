"""
Kinect Omni-Suite — Blender OSC / UDP Mocap Receiver
Listens on UDP port 9000 for fused OSC 1.0 packets emitted by KinectBridge:
  /kinect/skeleton/<JointName>   (x, y, z, trackingState)
  /kinect/face/pose              (yaw, pitch, roll, tx, ty, tz)
  /kinect/face/au                (jawLower, browRaiser, browLower, lipStretcher, lipRaiser, lipCornerDepressor)
  /kinect/hand/left & right      (normX, normY, gripped)

Run inside Blender's Scripting workspace or standalone with Python 3.
"""
import socket
import struct

LISTEN_HOST = "127.0.0.1"
LISTEN_PORT = 9000


def parse_osc_message(data: bytes):
    end = data.find(b"\x00")
    if end < 0:
        return None, []
    address = data[:end].decode("ascii", errors="ignore")
    pos = (end + 4) & ~3
    tend = data.find(b"\x00", pos)
    if tend < 0:
        return address, []
    tags = data[pos:tend].decode("ascii", errors="ignore")
    pos = (tend + 4) & ~3
    args = []
    for t in tags[1:]:
        if t == "f":
            args.append(struct.unpack(">f", data[pos:pos + 4])[0])
            pos += 4
        elif t == "i":
            args.append(struct.unpack(">i", data[pos:pos + 4])[0])
            pos += 4
    return address, args


def listen(max_packets=40):
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind((LISTEN_HOST, LISTEN_PORT))
    print(f"Listening for Kinect Omni-Suite OSC mocap on {LISTEN_HOST}:{LISTEN_PORT}...")
    try:
        for _ in range(max_packets):
            packet, _ = sock.recvfrom(4096)
            addr, args = parse_osc_message(packet)
            if addr:
                print(addr, [round(a, 3) if isinstance(a, float) else a for a in args])
    finally:
        sock.close()


if __name__ == "__main__":
    listen()
