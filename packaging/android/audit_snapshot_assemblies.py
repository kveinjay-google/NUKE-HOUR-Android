"""Check the guarded framebuffer snapshot API in the signed ARM64 APK."""
import ctypes
import ctypes.util
import os
from pathlib import Path
import struct
import sys
from zipfile import ZipFile


CONSUMERS = {"OpenRA.Mods.Common", "OpenRA.Mods.Cnc"}
GUARDED = b"\x00TryWorldBufferSnapshot\x00"
RAW = b"\x00WorldBufferSnapshot\x00"


def audit(apk):
    with ZipFile(apk) as archive:
        blob = archive.read("assemblies/assemblies.blob")
        manifest = archive.read("assemblies/assemblies.manifest").decode().splitlines()
    magic, version, count, _, _ = struct.unpack_from("<5I", blob)
    if (magic, version) != (0x41424158, 1):
        raise ValueError("Unsupported Android assembly store format")
    remaining = set(CONSUMERS)
    for line in manifest[1:]:
        _, _, store, index, name = line.split()
        if name not in CONSUMERS:
            continue
        index = int(index)
        if int(store) != 0 or not 0 <= index < count or name not in remaining:
            raise ValueError(f"Unexpected assembly store entry for {name}")
        offset, size, *_ = struct.unpack_from("<6I", blob, 20 + index * 24)
        if size == 0 or offset < 20 + count * 24 or offset + size > len(blob):
            raise ValueError(f"Invalid assembly bounds for {name}")
        data = blob[offset:offset + size]
        if data.startswith(b"XALZ"):
            _, _, length = struct.unpack_from("<3I", data)
            if not 0 < length <= 100 * 1024 * 1024:
                raise ValueError(f"Invalid decompressed size for {name}")
            library = os.environ.get("NUKEHOUR_LZ4_LIBRARY") or ctypes.util.find_library("lz4")
            if not library:
                library = "liblz4.dylib"
            decode = ctypes.CDLL(library).LZ4_decompress_safe
            decode.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int, ctypes.c_int]
            decode.restype = ctypes.c_int
            output = ctypes.create_string_buffer(length)
            if decode(data[12:], output, len(data) - 12, length) != length:
                raise ValueError(f"Unable to decompress {name}")
            data = output.raw
        if not data.startswith(b"MZ") or GUARDED not in data or RAW in data:
            raise ValueError(f"{name} must use the guarded world-buffer snapshot API")
        remaining.remove(name)
    if remaining:
        raise ValueError(f"Missing required assemblies: {', '.join(sorted(remaining))}")


if __name__ == "__main__":
    try:
        audit(Path(sys.argv[1]))
    except (OSError, KeyError, ValueError, struct.error) as error:
        sys.exit(str(error))
    print("Signed APK snapshot guard audit passed")
