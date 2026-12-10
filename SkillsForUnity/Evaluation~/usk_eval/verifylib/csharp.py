"""Source checks for short C# helpers whose package APIs should not run during grading."""
import re
from typing import NamedTuple

NAME = r"@?[A-Za-z_]\w*"
_TRIVIA = re.compile(
    r"(?P<comment>//[^\n]*|/\*.*?\*/)|(?P<literal>(?:\$@|@\$|@)\"(?:\"\"|[^\"])*\"|"
    r"\$?\"(?:\\.|[^\"\\])*\"|'(?:\\.|[^'\\])*')",
    re.S,
)


class Body(NamedTuple):
    declaration: re.Match
    code: str
    expression: bool


def code_only(source, literals=()):
    """Hide comments and literals so they cannot supply statements or unbalance braces."""
    def replace(match):
        text = match.group()
        if match.group("comment"):
            return " "
        return text if text in literals else '""'

    return _TRIVIA.sub(replace, source)


def declaration_body(code, declaration):
    """Return the first matching declaration with its balanced block or arrow expression."""
    for match in re.finditer(declaration, code):
        opener = re.match(r"\s*(\{|=>)", code[match.end():])
        if opener is None:
            continue
        start = match.end() + opener.end()
        is_expression = opener[1] == "=>"
        depth = 0 if is_expression else 1
        for boundary in re.finditer(r"[{};]", code[start:]):
            mark = boundary.group()
            if mark == "{":
                depth += 1
            elif mark == "}":
                depth -= 1
                if depth == 0 and not is_expression:
                    return Body(match, code[start:start + boundary.start()], False)
            elif depth == 0 and is_expression:
                return Body(match, code[start:start + boundary.start()], True)
    return None


def assignments(code, expression):
    """Simple variables assigned this expression, with the offset immediately after each assignment."""
    assignment = r"(?<![\w.@])(?P<name>" + NAME + r")\s*=\s*" + _parenthesized(expression) + r"\s*;"
    for match in re.finditer(assignment, code):
        if match["name"] != "_":
            yield match["name"], match.end()


def call_arguments(code, start):
    """Split arguments after an opening parenthesis, respecting nested calls and initializers."""
    arguments = []
    depth = 0
    previous = start
    for mark in re.finditer(r"[()[\]{},]", code[start:]):
        token = mark.group()
        offset = start + mark.start()
        if depth == 0 and token in (",", ")"):
            arguments.append(code[previous:offset].strip())
            if token == ")":
                break
            previous = offset + 1
        elif token in "([{":
            depth += 1
        elif token in ")]}":
            depth -= 1
    return arguments


def _parenthesized(expression):
    return r"(?:\(\s*)*(?:" + expression + r")(?:\s*\))*"


def returns_value(body, expression):
    """Recognize a direct return or the return of a local holding the call's result."""
    target = _parenthesized(expression)
    if body.expression:
        return re.fullmatch(r"\s*" + target + r"\s*", body.code) is not None
    if re.search(r"\breturn\b\s*" + target + r"\s*;", body.code):
        return True
    for name, start in assignments(body.code, expression):
        ident = r"(?<![\w.@])" + re.escape(name) + r"\b"
        returned = re.search(r"\breturn\b\s*" + _parenthesized(ident) + r"\s*;", body.code[start:])
        if returned is None:
            continue
        between = body.code[start:start + returned.start()]
        if not re.search(ident + r"\s*(?:=(?!=|>)|[+\-*/%&|^]=|\+\+|--)", between):
            return True
    return False


# Producer:Betsy
