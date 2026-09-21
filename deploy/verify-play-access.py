#!/usr/bin/env python3
"""Check whether a Play service-account key can read purchases for an app yet.

Talks to Google directly: no server, no build. Distinguishes the three states that
matter — credential rejected, credential fine but app access not propagated, and ready.
"""
import base64, json, subprocess, sys, tempfile, time, urllib.parse, os


def http(url, *, data=None, headers=()):
    """Return (status, body). Uses curl: this Python has no CA bundle configured."""
    cmd = ["curl", "-sS", "-m", "30", "-o", "-", "-w", "\n%{http_code}", url]
    for h in headers:
        cmd += ["-H", h]
    if data is not None:
        cmd += ["--data-binary", data]
    out = subprocess.run(cmd, capture_output=True, text=True).stdout
    body, _, status = out.rpartition("\n")
    return int(status or 0), body

KEY = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser("~/keys/corechoice-play.json")
PACKAGE = sys.argv[2] if len(sys.argv) > 2 else "com.adziusmaster.corechoice"
PRODUCT = sys.argv[3] if len(sys.argv) > 3 else "corechoice.analyses.10"
PROBE = "probe-not-a-real-purchase"

def b64u(raw: bytes) -> str:
    return base64.urlsafe_b64encode(raw).decode().rstrip("=")

with open(KEY) as fh:
    sa = json.load(fh)

now = int(time.time())
header = {"alg": "RS256", "typ": "JWT"}
claims = {
    "iss": sa["client_email"],
    "scope": "https://www.googleapis.com/auth/androidpublisher",
    "aud": sa.get("token_uri", "https://oauth2.googleapis.com/token"),
    "iat": now,
    "exp": now + 3600,
}
signing_input = f"{b64u(json.dumps(header).encode())}.{b64u(json.dumps(claims).encode())}"

with tempfile.NamedTemporaryFile("w", suffix=".pem", delete=False) as pem:
    pem.write(sa["private_key"])
    pem_path = pem.name
try:
    sig = subprocess.run(
        ["openssl", "dgst", "-sha256", "-sign", pem_path],
        input=signing_input.encode(), capture_output=True, check=True).stdout
finally:
    os.unlink(pem_path)

assertion = f"{signing_input}.{b64u(sig)}"

# --- exchange the assertion for an access token -------------------------------
body = urllib.parse.urlencode({
    "grant_type": "urn:ietf:params:oauth:grant-type:jwt-bearer",
    "assertion": assertion,
})
status, payload = http(claims["aud"], data=body)
if status != 200:
    print("RESULT: BAD KEY — Google rejected the credential itself.")
    print(f"  HTTP {status}: {payload[:400]}")
    print("  Create a fresh JSON key on the service account and try again.")
    sys.exit(1)
token = json.loads(payload)["access_token"]

print(f"Credential accepted. Service account: {sa['client_email']}")
print(f"Project: {sa.get('project_id')}\n")

# --- ask about a deliberately fake purchase token -----------------------------
url = (f"https://androidpublisher.googleapis.com/androidpublisher/v3/applications/"
       f"{PACKAGE}/purchases/products/{PRODUCT}/tokens/{PROBE}")
status, payload = http(url, headers=[f"Authorization: Bearer {token}"])
try:
    message = json.loads(payload)["error"]["message"]
except Exception:
    message = payload[:400]

if status == 200:
    print(f"RESULT: UNCLEAR — the probe token returned HTTP 200, which should not happen "
          f"for a fake token.")
    print(payload[:400])
    sys.exit(1)

if status in (401, 403):
    print("RESULT: NOT READY — Google authenticated the key but denied access to this app.")
    print(f"  HTTP {status}: {message}\n")
    print("  The key is fine. The Play Console link is not live yet. Check:")
    print("   - Play Console > Users and permissions: the account is Active, not 'Invited'")
    print(f"   - It has app access to {PACKAGE}, plus 'View financial data' and 'Manage orders'")
    print("   - The Play Android Developer API is enabled in the SAME project as the key")
    print("   - Otherwise: wait. Propagation can take up to 24 hours.")
    sys.exit(1)

if status in (400, 404):
    print("RESULT: READY — Google accepted the credential and answered for this app.")
    print(f"  HTTP {status}: {message}")
    print("  The probe token was rejected on its own merits, which is correct: it is not a")
    print("  real purchase. Safe to deploy.")
    sys.exit(0)

print(f"RESULT: UNCLEAR — HTTP {status}: {message}")
sys.exit(1)
