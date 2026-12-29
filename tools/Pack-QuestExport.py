"""Package a Unity Android project export using an existing PartyQuest APK as its shell.

The shell must have the same Android dependencies and manifest configuration.
Use the normal Unity APK build when those settings change.
"""
from pathlib import Path
import argparse
import shutil
import struct
import subprocess
import zipfile


def string_pool_chunk(original, strings):
    """Rebuild a style-free Android XML string pool without changing string indices."""
    kind, header, _ = struct.unpack_from("<HHI", original)
    count, styles, flags = struct.unpack_from("<III", original, 8)
    if kind != 1 or styles or count != len(strings):
        raise ValueError("Unsupported Android XML string pool")
    utf8 = bool(flags & 0x100)
    def len8(n):
        if n > 0x7fff: raise ValueError("String too long")
        return bytes((0x80 | (n >> 8), n & 255)) if n > 127 else bytes((n,))
    def len16(n):
        return struct.pack("<HH", 0x8000 | (n >> 16), n & 0xffff) if n > 0x7fff else struct.pack("<H", n)
    contents, offsets = bytearray(), []
    for value in strings:
        offsets.append(len(contents))
        utf16 = value.encode("utf-16le")
        units = len(utf16) // 2
        if utf8:
            encoded = value.encode("utf8")
            contents.extend(len8(units) + len8(len(encoded)) + encoded + b"\0")
        else:
            contents.extend(len16(units) + utf16 + b"\0\0")
    contents.extend(b"\0" * (-len(contents) % 4))
    result = bytearray(original[:header])
    start = header + 4 * count
    struct.pack_into("<I", result, 4, start + len(contents))
    struct.pack_into("<I", result, 16, flags & ~1)
    struct.pack_into("<I", result, 20, start)
    struct.pack_into("<I", result, 24, 0)
    result.extend(struct.pack("<" + "I" * count, *offsets))
    result.extend(contents)
    return result


def update_manifest(raw, version, code):
    data = bytearray(raw)
    u16 = lambda pos: struct.unpack_from("<H", data, pos)[0]
    u32 = lambda pos: struct.unpack_from("<I", data, pos)[0]
    strings = []
    pool_position = pool_length = None
    pos = 8
    while pos < len(data):
        kind, header, length = struct.unpack_from("<HHI", data, pos)
        if not length:
            raise ValueError("Invalid Android XML chunk")
        if kind == 1:
            pool_position, pool_length = pos, length
            count, flags, start = u32(pos + 8), u32(pos + 16), u32(pos + 20)
            for i in range(count):
                off = pos + start + u32(pos + header + i * 4)
                if flags & 256:
                    def read_length(p):
                        return (((data[p] & 127) << 8) | data[p + 1], p + 2) if data[p] & 128 else (data[p], p + 1)
                    _, off = read_length(off)
                    size, off = read_length(off)
                    strings.append(bytes(data[off:off + size]).decode("utf8"))
                else:
                    size = u16(off)
                    off += 2
                    strings.append(bytes(data[off:off + size * 2]).decode("utf-16le"))
        if kind == 0x102 and strings[u32(pos + 20)] == "manifest":
            start, size, count = u16(pos + 24), u16(pos + 26), u16(pos + 28)
            found = set()
            for i in range(count):
                attr = pos + 16 + start + i * size
                name = strings[u32(attr + 4)]
                if name == "versionCode":
                    if data[attr + 15] not in (0x10, 0x11):
                        raise ValueError("Unexpected versionCode type")
                    struct.pack_into("<I", data, attr + 16, code)
                    found.add(name)
                elif name == "versionName":
                    if data[attr + 15] != 3:
                        raise ValueError("Unexpected versionName type")
                    index = u32(attr + 16)
                    strings[index] = version
                    found.add(name)
            if found != {"versionCode", "versionName"}:
                raise ValueError("Missing version attributes")
            if pool_position is None:
                raise ValueError("Missing Android XML string pool")
            pool = string_pool_chunk(data[pool_position:pool_position + pool_length], strings)
            data[pool_position:pool_position + pool_length] = pool
            struct.pack_into("<I", data, 4, len(data))
            return bytes(data)
        pos += length
    raise ValueError("Missing manifest")


def main():
    parser = argparse.ArgumentParser()
    for name in ("base", "export", "work", "output", "sdk", "java", "keystore", "strip"):
        parser.add_argument("--" + name, type=Path, required=True)
    parser.add_argument("--version", default="PartyQuest")
    parser.add_argument("--code", type=int, default=5)
    args = parser.parse_args()
    source = args.export / "unityLibrary/src/main"
    data = source / "assets/bin/Data"
    native = source / "jniLibs/arm64-v8a/libil2cpp.so"
    if not (data / "data.unity3d").is_file() or not native.is_file():
        raise FileNotFoundError("Unity export is incomplete")
    if args.base.resolve() == args.output.resolve():
        raise ValueError("Base and output must differ")
    args.work.mkdir(parents=True, exist_ok=True)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    stripped = args.work / "native"
    stripped.mkdir(exist_ok=True)
    replacements = {}
    for library in sorted(native.parent.glob("*.so")):
        if library.name.endswith((".dbg.so", ".sym.so")):
            continue
        target = stripped / library.name
        subprocess.run([str(args.strip), "--strip-unneeded", "-o", str(target), str(library)], check=True)
        replacements["lib/arm64-v8a/" + library.name] = target
    unsigned = args.work / "unsigned.apk"
    with zipfile.ZipFile(args.base) as src, zipfile.ZipFile(unsigned, "w") as dst:
        for info in src.infolist():
            name = info.filename
            if name.startswith("assets/bin/Data/"):
                continue
            if name.upper().startswith("META-INF/") and (
                name.upper().endswith((".SF", ".RSA", ".DSA", ".EC")) or name.upper() == "META-INF/MANIFEST.MF"
            ):
                continue
            if name == "AndroidManifest.xml":
                dst.writestr(info, update_manifest(src.read(info), args.version, args.code))
            elif name in replacements:
                with replacements[name].open("rb") as fi, dst.open(info, "w") as fo:
                    shutil.copyfileobj(fi, fo, 1024 * 1024)
            else:
                with src.open(info) as fi, dst.open(info, "w") as fo:
                    shutil.copyfileobj(fi, fo, 1024 * 1024)
        for file in sorted(data.rglob("*")):
            if file.is_file() and not file.name.endswith(".tmp"):
                name = "assets/bin/Data/" + file.relative_to(data).as_posix()
                print("Packing", name, flush=True)
                dst.write(file, name, compress_type=zipfile.ZIP_STORED if file.suffix == ".unity3d" else zipfile.ZIP_DEFLATED)
    signer = [str(args.java), "-jar", str(args.sdk / "lib/apksigner.jar")]
    print("Aligning and signing", flush=True)
    subprocess.run(signer + ["sign", "--ks", str(args.keystore), "--ks-pass", "pass:android",
        "--key-pass", "pass:android", "--out", str(args.output), str(unsigned)], check=True)
    subprocess.run(signer + ["verify", "--print-certs", str(args.output)], check=True)
    subprocess.run([str(args.sdk / "zipalign.exe"), "-c", "-P", "16", "4", str(args.output)], check=True)
    print("Ready", args.output, args.output.stat().st_size, flush=True)


if __name__ == "__main__":
    main()
