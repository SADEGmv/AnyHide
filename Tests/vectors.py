"""Recreate independent v2 reader fixtures. Requires Python cryptography >= 44."""
from pathlib import Path
from struct import pack
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from cryptography.hazmat.primitives.kdf.hkdf import HKDF
from cryptography.hazmat.primitives.kdf.argon2 import Argon2id
from cryptography.hazmat.primitives.hashes import SHA256

out = Path(__file__).parent / "Vectors"
def fixture(name, path, ident, trailer=b'', suite=1):
    # Deterministic values are confined to these public test fixtures.
    key = bytes([ident])*32
    salt, nonce = bytes([ident])*16, bytes([ident])*12
    prefix = b'AnyXH\x02' + bytes([suite,0]) + salt + nonce
    kek = Argon2id(salt=salt, length=32, iterations=3, lanes=4,
                   memory_cost={1:65536, 2:262144}[suite]).derive(b'fixture')
    header = prefix + AESGCM(kek).encrypt(nonce, key, prefix)
    segment_salt, np = bytes(range(32)), bytes(range(7))
    derived = HKDF(algorithm=SHA256(),length=32,salt=segment_salt,info=header).derive(key)
    data = b'AnyHide fixture\n'
    entry = b'\x02' + pack('<i', len(path)) + path + pack('<q',len(data)) + data + b'\0'
    entry += bytes(4096 - len(entry))
    if name == 'shortpad': entry = entry[:-1]
    if name == 'badpad': entry = entry[:-1] + b'X'
    entry += trailer
    encoded = header + b'\x28' + segment_salt + np + AESGCM(derived).encrypt(np+b'\0\0\0\0\x01',entry,None)
    (out / (name+'.Anyxh')).write_bytes(encoded)
fixture('valid', b'note.txt',1)
fixture('valid-high', b'note.txt',7,suite=2)
fixture('traversal', b'../exit',2)
fixture('trailing', b'note.txt',3,b'X')
fixture('device', b'CON.txt',4)
fixture('shortpad', b'note.txt',5)
fixture('badpad', b'note.txt',6)
