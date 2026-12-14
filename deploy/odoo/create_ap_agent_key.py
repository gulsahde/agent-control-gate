"""Create (or rotate) the ap-agent API key and save it in deploy/.env.

Usage, from the deploy folder: python odoo/create_ap_agent_key.py
"""

import subprocess
import sys
from pathlib import Path

DEPLOY_DIR = Path(__file__).resolve().parent.parent
ENV_FILE = DEPLOY_DIR / ".env"

SHELL_COMMAND = [
    "docker", "compose", "exec", "-T", "odoo",
    "/entrypoint.sh", "odoo", "shell", "-d", "agc_dev", "--no-http", "--log-level=warn",
]


def create_key(setup_script, variable):
    """Run an Odoo setup script and store the key line it prints as `variable=...` in .env."""
    prefix = variable + "="
    script = (DEPLOY_DIR / "odoo" / setup_script).read_bytes()
    result = subprocess.run(SHELL_COMMAND, input=script, capture_output=True, cwd=DEPLOY_DIR)
    lines = result.stdout.decode(errors="replace").splitlines()
    key_line = next((line for line in lines if line.startswith(prefix)), None)
    if result.returncode != 0 or key_line is None:
        sys.exit("No key was created.\n" + result.stdout.decode(errors="replace")[-2000:]
                 + result.stderr.decode(errors="replace"))

    kept = [
        line for line in ENV_FILE.read_text(encoding="utf-8").splitlines()
        if not line.startswith(prefix)
    ]
    ENV_FILE.write_text("\n".join(kept + [key_line]) + "\n", encoding="utf-8", newline="\n")
    print(f"New {variable} saved to deploy/.env (valid for 90 days).")


if __name__ == "__main__":
    create_key("setup_ap_agent.py", "ODOO_API_KEY")
