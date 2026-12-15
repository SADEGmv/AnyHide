"""Rebuild the embedded password screening data from the pinned zxcvbn input.

Input: dropbox/zxcvbn, f0735425180b130d6c57efbc044a47c0c8f1fd65,
data/passwords.txt. The upstream MIT license is in licenses/zxcvbn.txt.
The installed app checks this local resource without transmitting passwords.
"""
import hashlib
import sys
from pathlib import Path

source = Path(sys.argv[1]).read_bytes()
expected = "6313cc5ef683a0461416318ee3b16f3d771a3cd10ea2aae54571d27ff95d951f"
if hashlib.sha256(source).hexdigest() != expected:
    raise SystemExit("Unexpected upstream content")

words = {line.rsplit(None, 1)[0].lower() for line in source.decode("utf-8").splitlines()}
words.update(("anyhide", "رمزعبور", "رمز عبور", "گذرواژه", "correct horse battery staple",
              "correcthorsebatterystaple", "this is my password", "thisismypassword"))
prefixes = sorted({hashlib.sha256(word.encode("utf-8")).digest()[:16] for word in words})
target = Path(__file__).resolve().parents[1] / "Core" / "CommonPasswords.bin"
target.write_bytes(b"".join(prefixes))
print(len(prefixes), "entries")
