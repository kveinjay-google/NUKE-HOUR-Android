"""Read named managed assemblies from a bounded .NET Android assembly store."""
import ctypes
import ctypes.util
import os
import re
import struct
from zipfile import ZipFile


MAX_STORE_BYTES = 256 * 1024 * 1024
MAX_ASSEMBLY_BYTES = 100 * 1024 * 1024


def read_assemblies(apk, names=None):
    remaining = set(names) if names is not None else None
    result = {}
    total_bytes = 0
    stores = {}
    with ZipFile(apk) as archive:
        if archive.getinfo("assemblies/assemblies.manifest").file_size > 2 * 1024 * 1024:
            raise ValueError("Android assembly manifest exceeds its inspection limit")
        manifest = archive.read("assemblies/assemblies.manifest").decode().splitlines()
        stored_bytes = 0
        for entry in archive.infolist():
            if not re.fullmatch(r"assemblies/assemblies(?:\.[a-zA-Z0-9_]+)?\.blob", entry.filename):
                continue
            stored_bytes += entry.file_size
            if stored_bytes > MAX_STORE_BYTES:
                raise ValueError("Android assembly stores exceed their inspection limit")
            blob = archive.read(entry)
            if len(blob) < 20:
                raise ValueError("Truncated Android assembly store header")
            magic, version, count, _, store_id = struct.unpack_from("<5I", blob)
            if (magic, version) != (0x41424158, 1) or not 0 < count <= 4096:
                raise ValueError("Unsupported Android assembly store format")
            header_size = 20 + count * 24
            if header_size > len(blob):
                raise ValueError("Truncated Android assembly store entries")
            if store_id in stores:
                raise ValueError("Ambiguous Android assembly store identity")
            stores[store_id] = (blob, count, header_size)
        if 0 not in stores:
            raise ValueError("Missing primary Android assembly store")
    indices = set()
    for line in manifest[1:]:
        fields = line.split()
        if len(fields) != 5:
            raise ValueError("Invalid Android assembly manifest entry")
        _, _, store, index, name = fields
        if names is not None and name not in names:
            continue
        if not re.fullmatch(r"[A-Za-z0-9_.+-]+", name) or name in {".", ".."}:
            raise ValueError("Invalid Android assembly name")
        index = int(index)
        store_id = int(store)
        identity = (store_id, index)
        if store_id not in stores:
            raise ValueError(f"Unexpected assembly store entry for {name}")
        blob, count, header_size = stores[store_id]
        if not 0 <= index < count or name in result or identity in indices:
            raise ValueError(f"Unexpected assembly store entry for {name}")
        indices.add(identity)
        offset, size, *_ = struct.unpack_from("<6I", blob, 20 + index * 24)
        if not 0 < size <= MAX_ASSEMBLY_BYTES or offset < header_size or offset + size > len(blob):
            raise ValueError(f"Invalid assembly bounds for {name}")
        data = blob[offset:offset + size]
        if data.startswith(b"XALZ"):
            if len(data) < 12:
                raise ValueError(f"Truncated compressed assembly header for {name}")
            _, _, length = struct.unpack_from("<3I", data)
            if not 0 < length <= MAX_ASSEMBLY_BYTES:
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
        if not data.startswith(b"MZ"):
            raise ValueError(f"Invalid managed assembly for {name}")
        total_bytes += len(data)
        if total_bytes > MAX_STORE_BYTES:
            raise ValueError("Decompressed Android assemblies exceed their inspection limit")
        result[name] = data
        if remaining is not None:
            remaining.remove(name)
    if remaining:
        raise ValueError(f"Missing required assemblies: {', '.join(sorted(remaining))}")
    return result
