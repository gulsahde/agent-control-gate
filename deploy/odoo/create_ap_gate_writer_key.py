"""Create (or rotate) the ap-gate-writer API key and save it in deploy/.env.

Usage, from the deploy folder: python odoo/create_ap_gate_writer_key.py
"""

from create_ap_agent_key import create_key

if __name__ == "__main__":
    create_key("setup_ap_gate_writer.py", "ODOO_WRITE_API_KEY")
