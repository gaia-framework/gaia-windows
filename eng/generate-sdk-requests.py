"""Generate .NET HTTP request builders from the Framework release openapi.json."""
import argparse
import json
import re
from pathlib import Path


def identifier(name):
    return "".join(word[0].upper() + word[1:] for word in re.findall(r"[a-zA-Z0-9]+", name))


def argument(name):
    word = identifier(name)
    word = word[0].lower() + word[1:]
    return "@" + word if word in {"event", "params", "default", "from", "object", "namespace", "ref"} else word


def literal(value):
    return json.dumps(value, ensure_ascii=True)


def parameter_type(path, location, param):
    schema = param["schema"]
    kind = {"integer": "long", "number": "double", "boolean": "bool", "string": "string"}.get(schema.get("type"))
    if not kind and schema.get("anyOf") and all(choice.get("type") == "string" for choice in schema["anyOf"]):
        kind = "string"
    if not kind or location not in {"query", "header"}:
        raise ValueError(f"Unsupported parameter {path} {param}")
    return kind


def parameters_for(path, spec, inherited):
    parameters = {(p["in"], p["name"]): p for p in inherited + spec.get("parameters", [])}
    variables = re.findall(r"{([^}]+)}", path)
    args = [("string", argument(name), True) for name in variables]
    body = spec.get("requestBody")
    if body:
        args.append(("HttpContent", "content", body.get("required", False)))
    fields = []
    headers = []
    for (location, name), param in parameters.items():
        if location == "path":
            continue
        kind = parameter_type(path, location, param)
        arg = argument(name)
        if any(existing == arg for _, existing, _ in args):
            arg = location + identifier(name)
        required = param.get("required", False)
        # Preserve SDK 4's nullable revision signatures. Modern servers reject
        # missing revisions rather than deleting an entry without a precondition.
        if name == "revision" and spec["operationId"] in {"forgetAssistantIdentityEntry", "forgetGaiaIdentityEntry"}:
            required = False
        args.append((kind, arg, required))
        (fields if location == "query" else headers).append((name, arg, kind, required))

    return variables, sorted(args, key=lambda arg: not arg[2]), fields, headers


def append_query(lines, fields):
    lines.append("        var queryParts = new List<string>();")
    for name, arg, kind, required in fields:
        value = arg if required or kind == "string" else arg + ".Value"
        if kind == "bool":
            value = f'({value} ? "true" : "false")'
        elif kind != "string":
            value += ".ToString(CultureInfo.InvariantCulture)"
        call = f'queryParts.Add({literal(name + "=")} + Uri.EscapeDataString({value}));'
        lines.append("        " + ("" if required else f"if ({arg} is not null) ") + call)


def append_headers(lines, ctor, headers):
    lines.append("        var request = " + ctor)
    for name, arg, _, required in headers:
        lines.append("        " + ("" if required else f"if ({arg} is not null) ") + f"request.Headers.Add({literal(name)}, {arg});")
    lines.append("        return request;")


def operation(path, method, spec, inherited):
    variables, args, fields, headers = parameters_for(path, spec, inherited)
    body = spec.get("requestBody")

    def declaration(arg):
        kind, name, required = arg
        return f"{kind} {name}" if required else f"{kind}? {name} = null"

    signature = ", ".join(declaration(arg) for arg in args)
    route = re.sub(r"{([^}]+)}", lambda m: "{Segment(" + argument(m[1]) + ")}", path)
    expression = ("$" if variables else "") + literal(route)
    lines = [f"    /// <summary>Builds {method.upper()} /api/v1/{path}.</summary>",
             f"    public static HttpRequestMessage {identifier(spec['operationId'])}({signature})", "    {"]
    for kind, name, required in args:
        if required and (kind in {"string", "HttpContent"}) and name not in [argument(p) for p in variables]:
            lines.append(f"        ArgumentNullException.ThrowIfNull({name});")
    if fields:
        append_query(lines, fields)
        expression += ' + (queryParts.Count == 0 ? "" : "?" + string.Join(\'&\', queryParts))'
    content = " { Content = content }" if body else ""
    ctor = f"new HttpRequestMessage(HttpMethod.{method.capitalize()}, {expression}){content};"
    if headers:
        append_headers(lines, ctor, headers)
    else:
        lines.append("        return " + ctor)
    lines.append("    }")
    # Keep the original one-argument method for existing compiled SDK consumers.
    if spec["operationId"] == "generateVideo" and any(name == "delivery" for _, name, _ in args):
        lines.extend(["", "    public static HttpRequestMessage GenerateVideo(HttpContent content) =>",
                      "        GenerateVideo(content, delivery: null);"])
    if spec["operationId"] == "listVoiceSessions" and any(name == "pendingOnly" for _, name, _ in args):
        # The second positional argument was the cursor in SDK 4.11.
        lines.extend(["", "    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]",
                      "    public static HttpRequestMessage ListVoiceSessions(string conversationId, string? before = null) =>",
                      "        ListVoiceSessions(conversationId, pendingOnly: null, before: before);"])
    return "\n".join(lines)


def generate(document):
    groups = {}
    for full_path, item in document["paths"].items():
        if not full_path.startswith("/api/v1/"):
            continue
        for method, spec in item.items():
            if method not in {"get", "post", "put", "patch", "delete", "head", "options"}:
                continue
            group = identifier(spec["tags"][0])
            code = operation(full_path[len("/api/v1/"):], method, spec, item.get("parameters", []))
            groups.setdefault(group, []).append((spec["operationId"], code))
    parts = ["// <auto-generated/>", "#nullable enable", "using System.Globalization;",
             "using static Gaia.Sdk.Protocol.RequestPath;", "", "namespace Gaia.Sdk.Protocol;"]
    for group, operations in sorted(groups.items()):
        parts += ["", f"public static class {group}Requests", "{",
                  "\n\n".join(code for _, code in sorted(operations)), "}"]
    return "\n".join(parts) + "\n"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("specification", type=Path)
    args = parser.parse_args()
    output = Path(__file__).resolve().parents[1] / "src/Gaia.Sdk/Protocol/Requests.g.cs"
    from typed_protocol import generate_typed

    document = json.loads(args.specification.read_text(encoding="utf-8-sig"))
    output.write_text(generate(document), encoding="utf-8", newline="\n")
    generate_typed(document, output.parent, identifier, parameters_for)
