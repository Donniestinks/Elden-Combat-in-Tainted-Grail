"""Reads the few files that the setup needs out of an installed ELDEN RING.

An archive is a pair: NAME.bhd says what is where, encrypted with RSA so that the public key
opens it, and NAME.bdt holds the files, some with stretches of AES. A file is known by a hash
of its path. regulation.bin is one AES-CBC file. Nothing is written to the game's folder."""
import ctypes
import struct
from pathlib import Path

# Modulus and exponent of the public keys that the game carries.
KEYS = {
    'Data3': ((
        'bd144d06756add692708d1eb2517a5704036bff3b32a5424c59c35c8a965d18d8a9fa1bdb6cf7849f81961b7450a7217cb93'
        '44bb21d12abc57cf9beeae386b72ea18008d995215cf5d925d807cb069cfe2dd2fc863457f7836ea7a9c89587a4fe88e7ae7'
        '24aa968975a7f0527158db12c572bd91ad5885cb3c36f1e04605280e41e76b8ae86773e2a732545b5512136832f83e1285a7'
        'c8b0fb114cee0762a1978e82b8d89cb725ab2e5207829289af5403f1ad257743c33c70d99f4deae900ef65ddb7516d9df49f'
        'bf1de06de768f4f3eaa80573f0867759b263cc5a78100da8a4e8533b1154507ad28f8ba879ba9ad598c012e7047f8d02154c'
        'ca538ffcc977'), 0x5eccde43),
    'sd': ((
        '99827fe46254e1ba094af67cd4114e1d84c674158f1e7598972df25a8d350588c6467cfc3539330c7531b1b8c882d1b95eab'
        '107d9b2d6482d0f7b860488e40680a021ab4fcb27d0f7978368b498ac0bdb58118d151dbcf0e9d58fbb860ac6c2e4e48f272'
        'aaac43fa882e6e0dbc91ef19177bc4b389f6bb36cf062171e455aeaf575360176dd638a5d090dfe1eea1a162274756d25cb9'
        'a9d1178db4afd901187b7ea7582b6c77a84463d2e36c15fc0f57cadc3d9ce82d2035d1c9187da210e35437a0cc2bdb74bf62'
        '419f008e650ed6f86b7b4a934dae4c7cc4a10cf201fd9dad7483d9ded753223b51672e6f22e333b155d3c74012880a429c19'
        '2d68dc2d9d7f'), 0x5f0fdfdf),
}
REGULATION = bytes.fromhex('99bffc366a6bc8c6f5827d093602d676c42892a01c207fb024d3af4e493fef99')
PLAYER = ['/chr/c0000%s.anibnd.dcx' % part for part in ('', '_a00_hi', '_a00_md', '_a00_lo', '_a0x', '_a1x', '_a2x', '_a3x', '_a4x', '_a5x', '_a6x', '_a9x', '_dlc01', '_dlc02')]
SOUNDS = {'/cs_smain.bnk': 'sd/cs_smain.bnk', '/enus/cs_main.bnk': 'sd/enus/cs_main.bnk'}


def path_hash(path):
    value = 0
    for c in path.lower().encode(): value = (value * 133 + c) % 2 ** 64
    return value


def index(path, key):
    """{hash: (where, length with padding, length, AES key or None, encrypted stretches)}"""
    modulus, exponent = int(key[0], 16), key[1]; raw = Path(path).read_bytes()
    text = b''.join(pow(int.from_bytes(raw[i:i + 256], 'big'), exponent, modulus).to_bytes(256, 'big')[1:] for i in range(0, len(raw), 256))
    if text[:4] != b'BHD5': raise ValueError('%s is not as expected; has the game changed?' % path)
    buckets, = struct.unpack_from('<i', text, 16); salt, = struct.unpack_from('<i', text, 24); files = {}
    for b in range(buckets):
        count, first = struct.unpack_from('<ii', text, 28 + salt + 8 * b)
        for i in range(count):
            name, padded, length, where, _, secret = struct.unpack_from('<Q2i3q', text, first + 40 * i); aes, parts = None, []
            if secret:
                n, = struct.unpack_from('<i', text, secret + 16); aes = text[secret:secret + 16]
                parts = [struct.unpack_from('<2q', text, secret + 20 + 16 * k) for k in range(n)]
            files[name] = (where, padded, length, aes, parts)
    return files


def aes(key, data, start=None):
    """Opens whole blocks with Windows' own AES; with `start`, chained (CBC)."""
    lib = ctypes.WinDLL('bcrypt'); void, uint = ctypes.c_void_p, ctypes.c_ulong; provider, handle, done = void(), void(), uint()

    def ok(status):
        if status: raise OSError('Windows could not decrypt (%08x)' % (status & 0xFFFFFFFF))

    ok(lib.BCryptOpenAlgorithmProvider(ctypes.byref(provider), ctypes.c_wchar_p('AES'), None, 0))
    try:
        mode = ctypes.create_unicode_buffer('ChainingModeCBC' if start else 'ChainingModeECB')
        ok(lib.BCryptSetProperty(provider, ctypes.c_wchar_p('ChainingMode'), mode, ctypes.sizeof(mode), 0))
        ok(lib.BCryptGenerateSymmetricKey(provider, ctypes.byref(handle), None, 0, key, len(key), 0))
        out = ctypes.create_string_buffer(len(data)); first = ctypes.create_string_buffer(start, 16) if start else None
        ok(lib.BCryptDecrypt(handle, data, len(data), None, first, 16 if start else 0, out, len(data), ctypes.byref(done), 0))
        return out.raw[:done.value]
    finally:
        if handle: lib.BCryptDestroyKey(handle)
        lib.BCryptCloseAlgorithmProvider(provider, 0)


def unpack(archive, key, wanted, out):
    """Writes the `wanted` {path in the game: path under out}; returns those not there."""
    files = index(str(archive) + '.bhd', KEYS[key]); missing = []
    with open(str(archive) + '.bdt', 'rb') as bdt:
        for path, name in wanted.items():
            if path_hash(path) not in files: missing.append(path); continue
            where, padded, length, secret, parts = files[path_hash(path)]; bdt.seek(where); data = bytearray(bdt.read(padded))
            for a, b in parts:
                if 0 <= a < b: data[a:b] = aes(secret, bytes(data[a:b]))
            to = Path(out) / name; to.parent.mkdir(parents=True, exist_ok=True); to.write_bytes(data[:length] if length else data)
    return missing


def regulation(game, out, bnd4):
    """The game's parameter tables, one file each. `bnd4` is erfmt's reader."""
    import zstandard
    raw = (Path(game) / 'regulation.bin').read_bytes(); data = aes(REGULATION, raw[16:len(raw) - len(raw) % 16], raw[:16])
    if data[:4] == b'DCX\0':
        size, packed = struct.unpack_from('>2I', data, 28); data = zstandard.ZstdDecompressor().decompress(data[76:76 + packed], max_output_size=size)
    if data[:4] != b'BND4': raise ValueError('regulation.bin is not as expected; has the game changed?')
    to = Path(out) / 'regulation-bin'; to.mkdir(parents=True, exist_ok=True)
    for _, name, d in bnd4(data): (to / name.replace('\\', '/').split('/')[-1]).write_bytes(d)
