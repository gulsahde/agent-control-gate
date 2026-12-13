import asyncio

from pydantic_ai.exceptions import ToolFailed
from pydantic_ai.toolsets import FunctionToolset

from ap_agent import ask, gate_toolset, main

BILL = {
    "vendorName": "Example GmbH",
    "vendorInvoiceNumber": "EX-1",
    "amountDue": 1190.0,
    "currency": "EUR",
    "dueDate": "2026-01-01",
}


def gate_returning(bills, truncated=False, calls=None):
    def list_open_bills(dueWithinDays: int | None = None) -> dict:
        if calls is not None:
            calls.append(dueWithinDays)
        return {"today": "2026-01-03", "bills": bills, "truncated": truncated}

    return FunctionToolset([list_open_bills])


def test_asks_for_the_next_seven_days_and_reports_overdue_bills():
    calls = []
    toolset = gate_returning([{"bill": BILL, "daysUntilDue": -2}], calls=calls)

    answer = asyncio.run(ask("Which bills are due this week?", toolset))

    assert calls == [7]
    assert "Example GmbH, EX-1: 1,190.00 EUR, 2026-01-01 (OVERDUE by 2 day(s))" in answer


def test_says_when_the_list_is_incomplete():
    answer = asyncio.run(ask("?", gate_returning([], truncated=True)))

    assert "incomplete" in answer


def test_does_not_invent_an_answer_when_the_tool_fails():
    def list_open_bills(dueWithinDays: int | None = None) -> dict:
        raise ToolFailed("The ERP is not reachable.")

    answer = asyncio.run(ask("?", FunctionToolset([list_open_bills])))

    assert "could not read the bills: The ERP is not reachable." in answer


def test_exits_with_an_error_when_the_gate_is_down(monkeypatch, capsys):
    monkeypatch.setenv("GATE_URL", "http://127.0.0.1:1/mcp")
    monkeypatch.delenv("AGENT_MODEL", raising=False)
    monkeypatch.setattr("sys.argv", ["ap_agent.py"])

    assert main() == 1
    assert "Could not answer" in capsys.readouterr().err


def test_gate_toolset_reports_tool_errors_without_retrying():
    assert gate_toolset("http://localhost:5100/mcp").tool_error_behavior == "failed"
