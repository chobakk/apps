#!/usr/bin/env python3
"""Asks for the administrator's first password and prints the ADMIN_HASH that release.sh builds into the app."""
import getpass, hashlib, os
stretched = hashlib.pbkdf2_hmac("sha256", getpass.getpass().encode(), b"ContractorApp administrator", 1_000_000).hex().upper()
salt = os.urandom(4)
# The format SQL Server itself stores: version, salt, SHA-512 of the UTF-16 password and the salt.
print("0x0200" + (salt + hashlib.sha512(stretched.encode("utf-16-le") + salt).digest()).hex().upper())
