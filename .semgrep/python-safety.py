# ruleid: python-safety
subprocess.run(text, shell=True)
# ruleid: python-safety
os.system(text)
# ruleid: python-safety
name = tempfile.mktemp()
# ruleid: python-safety
context.verify_mode = ssl.CERT_NONE
# ok: python-safety
subprocess.run(["git", "status"], check=True)
# ok: python-safety
handle, name = tempfile.mkstemp()
