#!/usr/bin/env python3
"""Writes tests/Darkraise.Core.Tests/Inference/Templates/prompts.json: what Jinja makes of published chat templates with tools.

prompts.py write --models <folder>
prompts.py check --models <folder>
prompts.py show --models <folder> <case>

The folder is the one that `models.py fetch templates` fills; without --models it is the one that DARKRAISE_INFERENCE_MODELS
names. The file holds the inputs, which were written for it, and of each prompt only the length and the SHA-256 in UTF-8,
because most of a prompt with tools is the text of its template. For a case that fails, `show` prints what Jinja gives.

The templates are rendered with the settings of transformers 5.27.1 (utils/chat_template_utils.py), in the sandbox of Jinja.
"""

import argparse
import datetime
import hashlib
import importlib.metadata
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "tests", "Darkraise.Core.Tests", "Inference", "Templates", "prompts.json")
JINJA = "3.1.6"
# The clock of the tests.
NOW = datetime.datetime(2026, 12, 31, 9, 5, 7)
MODELS = ("Qwen2.5-0.5B-Instruct", "Qwen3-0.6B", "Llama-3.2-1B-Instruct", "Qwen3.5-0.8B", "Qwen3.5-4B")

TOOLS = [
    {
        "name": "get_weather",
        "description": 'The weather of a "city" <today> & later.',
        "parameters": {
            "type": "object",
            "properties": {
                "city": {"type": "string", "description": "Such as Huế."},
                "days": {"type": "integer", "minimum": 1},
                "metric": {"type": ["boolean", "null"]},
            },
            "required": ["city"],
            "additionalProperties": False,
        },
    },
    {"name": "get-time_2", "description": "", "parameters": {"type": "object", "properties": {}}},
]

WEATHER = {"id": "call_1", "name": "get_weather", "arguments": {"city": "Huế \"old\"\n", "days": 2, "metric": None, "far": [0.5, {}]}}
TIME = {"id": "call_2", "name": "get-time_2", "arguments": {}}
VALUES = {"text": "a\n\"é\"", "empty": "", "yes": True, "no": False, "none": None, "half": -0.5, "map": {"on": True, "é": [None, "<"]}}
SYSTEM = {"role": "system", "content": "Be brief."}
ASKED = {"role": "user", "content": "How is the weather?"}


def called(*calls, content="", reasoning=""):
    return {"role": "assistant", "content": content, "reasoning": reasoning, "calls": list(calls)}


def result(call, content):
    return {"role": "tool", "content": content, "answered": {"id": call["id"], "name": call["name"]}}


RESULT = result(WEATHER, '{"degrees": 21.5, "sky": "clear 😀"}')
CONVERSATIONS = {
    "tools": [ASKED],
    "tools and a system prompt": [SYSTEM, ASKED],
    "a call and its result": [SYSTEM, ASKED, called(WEATHER), RESULT],
    "text and reasoning before a call": [ASKED, called(WEATHER, content="I look.", reasoning="It asks for\nthe sky."), RESULT],
    "two calls and their results": [ASKED, called(WEATHER, TIME), RESULT, result(TIME, "Error: no clock")],
    "a question behind a call": [
        ASKED,
        called(TIME, reasoning="First the time."),
        result(TIME, "12:00"),
        called(WEATHER),
        RESULT,
        called(content="It is warm.", reasoning="Done."),
        {"role": "user", "content": " And <tool_call> tomorrow?\n"},
    ],
}


def inputs():
    """The cases without what the templates make of them."""
    cases = []
    for model in MODELS:
        for name, messages in CONVERSATIONS.items():
            cases.append({"name": f"{model}: {name}", "model": model, "tools": True, "messages": messages})
        cases.append(
            {"name": f"{model}: a call without tools", "model": model, "tools": False, "messages": [ASKED, called(WEATHER), RESULT]}
        )
    # Each says the opposite of what its template does by itself.
    for model, thinking in (("Qwen3-0.6B", False), ("Qwen3.5-0.8B", True), ("Qwen3.5-4B", False)):
        name = f"{model}: {'thinking' if thinking else 'no thinking'}"
        cases.append({"name": name, "model": model, "thinking": thinking, "tools": True, "messages": [ASKED]})
    # These templates write each argument by its type.
    for model in ("Qwen3.5-0.8B", "Qwen3.5-4B"):
        call = {"id": "call_1", "name": "get_weather", "arguments": VALUES}
        messages = [ASKED, called(call), result(call, "ok")]
        cases.append({"name": f"{model}: values of each type", "model": model, "tools": True, "messages": messages})
    return cases


def load(folder, model):
    """A template and the special tokens of its model."""
    with open(os.path.join(folder, model, "tokenizer_config.json"), encoding="utf-8") as file:
        settings = json.load(file)
    path = os.path.join(folder, model, "chat_template.jinja")
    if os.path.exists(path):
        with open(path, encoding="utf-8", newline="") as file:
            source = file.read()
    else:
        source = settings["chat_template"]
    return source, {name: value for name, value in settings.items() if name.endswith("_token") and isinstance(value, str)}


def environment():
    import jinja2
    import jinja2.ext
    import jinja2.sandbox

    def tojson(value, ensure_ascii=False, indent=None, separators=None, sort_keys=False):
        return json.dumps(value, ensure_ascii=ensure_ascii, indent=indent, separators=separators, sort_keys=sort_keys)

    def refuse(message):
        raise jinja2.exceptions.TemplateError(message)

    made = jinja2.sandbox.ImmutableSandboxedEnvironment(
        trim_blocks=True, lstrip_blocks=True, extensions=[jinja2.ext.loopcontrols]
    )
    made.filters["tojson"] = tojson
    made.globals["raise_exception"] = refuse
    made.globals["strftime_now"] = NOW.strftime
    return made


def to_message(message, source):
    written = {"role": message["role"], "content": message["content"]}
    if message["role"] == "assistant" and "reasoning_content" in source:
        written["reasoning_content"] = message.get("reasoning", "")
    if message.get("calls"):
        written["tool_calls"] = [
            {"id": call["id"], "type": "function", "function": {"name": call["name"], "arguments": call["arguments"]}}
            for call in message["calls"]
        ]
    if "answered" in message:
        written |= {"name": message["answered"]["name"], "tool_call_id": message["answered"]["id"]}
    return written


def render(case, folder):
    """The prompt, or None when the template refuses the conversation."""
    import jinja2

    source, tokens = load(folder, case["model"])
    variables = {"enable_thinking": case["thinking"]} if "thinking" in case else {}
    try:
        return environment().from_string(source).render(
            messages=[to_message(message, source) for message in case["messages"]],
            tools=[{"type": "function", "function": tool} for tool in TOOLS] if case["tools"] else None,
            documents=None,
            add_generation_prompt=True,
            **tokens,
            **variables,
        )
    except jinja2.exceptions.TemplateError as error:
        if type(error) is not jinja2.exceptions.TemplateError:
            raise
        return None


def describe(prompt):
    if prompt is None:
        return {"isRefused": True}
    data = prompt.encode("utf-8")
    return {"length": len(data), "sha256": hashlib.sha256(data).hexdigest()}


def write(folder):
    cases = [case | describe(render(case, folder)) for case in inputs()]
    return json.dumps({"tools": TOOLS, "cases": cases}, ensure_ascii=False, indent=2) + "\n"


def main(arguments=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("command", choices=["write", "check", "show"])
    parser.add_argument("case", nargs="?")
    parser.add_argument("--models", default=os.environ.get("DARKRAISE_INFERENCE_MODELS"))
    options = parser.parse_args(arguments)
    if not options.models:
        parser.error("name a folder with --models or DARKRAISE_INFERENCE_MODELS")
    if (found := importlib.metadata.version("jinja2")) != JINJA:
        parser.error(f"jinja2 {JINJA} is needed, and this is {found}")
    if options.command == "show":
        case = next((case for case in inputs() if case["name"] == options.case), None)
        if case is None:
            parser.error("name one of: " + "; ".join(case["name"] for case in inputs()))
        prompt = render(case, options.models)
        print("The template refuses the conversation." if prompt is None else prompt)
        return 0

    text = write(options.models)
    if options.command == "write":
        with open(OUT, "w", encoding="utf-8", newline="\n") as file:
            file.write(text)
        return 0
    with open(OUT, encoding="utf-8") as file:
        is_equal = file.read() == text
    print("equal" if is_equal else f"{OUT} differs from what Jinja gives", file=sys.stdout if is_equal else sys.stderr)
    return 0 if is_equal else 1


if __name__ == "__main__":
    sys.exit(main())
