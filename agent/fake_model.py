"""A scripted stand-in for a language model.

It does not read the question: it always asks for the bills due within 7 days and
formats whatever the tool returns. This makes the path from agent to gate testable
without an API key and with the same result every time.
"""

from pydantic_ai.messages import ModelMessage, ModelResponse, TextPart, ToolCallPart, ToolReturnPart
from pydantic_ai.models.function import AgentInfo, FunctionModel

PREFIX = "[fake model]"


def fake_model() -> FunctionModel:
    return FunctionModel(_respond, model_name="fake-ap-model")


def _respond(messages: list[ModelMessage], info: AgentInfo) -> ModelResponse:
    returned = next((p for p in messages[-1].parts if isinstance(p, ToolReturnPart)), None)
    if returned is None:
        return ModelResponse(parts=[ToolCallPart("list_open_bills", {"dueWithinDays": 7})])

    if returned.outcome != "success":
        return ModelResponse(parts=[TextPart(f"{PREFIX} I could not read the bills: {returned.content}")])

    return ModelResponse(parts=[TextPart(_format(returned.content))])


def _format(result: dict) -> str:
    lines = [f"{PREFIX} Open bills due within 7 days of {result['today']}, including overdue ones:"]
    for item in result["bills"]:
        bill, days = item["bill"], item["daysUntilDue"]
        if days is None:
            when = "no due date"
        elif days < 0:
            when = f"OVERDUE by {-days} day(s)"
        else:
            when = f"due in {days} day(s)"
        lines.append(
            f"- {bill['vendorName']}, {bill['vendorInvoiceNumber']}: "
            f"{bill['amountDue']:,.2f} {bill['currency']}, {bill['dueDate']} ({when})"
        )
    if not result["bills"]:
        lines.append("- none")
    if result["truncated"]:
        lines.append("The list is incomplete: the gate returned only the first bills.")
    return "\n".join(lines)
