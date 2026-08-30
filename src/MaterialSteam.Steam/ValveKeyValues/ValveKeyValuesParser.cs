using System.Text;

namespace MaterialSteam.Steam.ValveKeyValues;

/// <summary>
/// Parses Valve KeyValues 1 text while preserving duplicate keys and original entry order.
/// </summary>
public sealed class ValveKeyValuesParser
{
    public ValveKeyValueObject Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var parser = new Parser(text);
        return parser.ParseDocument();
    }

    private enum TokenKind
    {
        End,
        Text,
        OpenBrace,
        CloseBrace,
        Condition,
    }

    private readonly record struct Token(TokenKind Kind, string Text, int Offset, int Line, int Column);

    private sealed class Parser(string text)
    {
        private readonly Lexer _lexer = new(text);
        private Token? _lookahead;

        public ValveKeyValueObject ParseDocument()
        {
            if (Peek().Kind == TokenKind.OpenBrace)
            {
                Read();
                var wrapped = ParseObject(expectCloseBrace: true);
                EnsureEnd();
                return wrapped;
            }

            var document = ParseObject(expectCloseBrace: false);
            EnsureEnd();
            return document;
        }

        private ValveKeyValueObject ParseObject(bool expectCloseBrace)
        {
            var properties = new List<ValveKeyValueProperty>();

            while (true)
            {
                var next = Peek();
                if (next.Kind == TokenKind.End)
                {
                    if (expectCloseBrace)
                    {
                        throw Error(next, "Unexpected end of file; expected '}'");
                    }

                    break;
                }

                if (next.Kind == TokenKind.CloseBrace)
                {
                    if (!expectCloseBrace)
                    {
                        throw Error(next, "Unexpected '}'");
                    }

                    Read();
                    break;
                }

                if (next.Kind == TokenKind.Condition)
                {
                    // Conditions apply to the preceding entry. Evaluation is intentionally left
                    // to the caller; accepting them here keeps general Valve files parseable.
                    Read();
                    continue;
                }

                var key = Require(TokenKind.Text, "Expected a key");
                var valueToken = Read();
                ValveKeyValue value = valueToken.Kind switch
                {
                    TokenKind.Text => new ValveKeyValueString(valueToken.Text),
                    TokenKind.OpenBrace => ParseObject(expectCloseBrace: true),
                    _ => throw Error(valueToken, $"Expected a value or '{{' after key '{key.Text}'"),
                };

                properties.Add(new ValveKeyValueProperty(key.Text, value));

                while (Peek().Kind == TokenKind.Condition)
                {
                    Read();
                }
            }

            return new ValveKeyValueObject(properties);
        }

        private void EnsureEnd()
        {
            var token = Read();
            if (token.Kind != TokenKind.End)
            {
                throw Error(token, "Unexpected content after the document");
            }
        }

        private Token Require(TokenKind kind, string message)
        {
            var token = Read();
            return token.Kind == kind ? token : throw Error(token, message);
        }

        private Token Peek() => _lookahead ??= _lexer.Next();

        private Token Read()
        {
            var token = Peek();
            _lookahead = null;
            return token;
        }

        private static ValveKeyValuesParseException Error(Token token, string message) =>
            new(message, token.Offset, token.Line, token.Column);
    }

    private sealed class Lexer(string text)
    {
        private int _offset;
        private int _line = 1;
        private int _column = 1;

        public Token Next()
        {
            SkipTrivia();

            if (AtEnd)
            {
                return Token(TokenKind.End, string.Empty);
            }

            return Current switch
            {
                '{' => SingleCharacter(TokenKind.OpenBrace),
                '}' => SingleCharacter(TokenKind.CloseBrace),
                '"' => QuotedText(),
                '[' => Condition(),
                _ => BareText(),
            };
        }

        private void SkipTrivia()
        {
            while (!AtEnd)
            {
                if (char.IsWhiteSpace(Current) || Current == '\uFEFF')
                {
                    Advance();
                    continue;
                }

                if (Current == '/' && PeekCharacter(1) == '/')
                {
                    Advance();
                    Advance();
                    while (!AtEnd && Current != '\n')
                    {
                        Advance();
                    }

                    continue;
                }

                if (Current == '/' && PeekCharacter(1) == '*')
                {
                    var start = Location();
                    Advance();
                    Advance();
                    while (!AtEnd && !(Current == '*' && PeekCharacter(1) == '/'))
                    {
                        Advance();
                    }

                    if (AtEnd)
                    {
                        throw new ValveKeyValuesParseException(
                            "Unterminated block comment",
                            start.Offset,
                            start.Line,
                            start.Column);
                    }

                    Advance();
                    Advance();
                    continue;
                }

                break;
            }
        }

        private Token QuotedText()
        {
            var start = Location();
            Advance();
            var builder = new StringBuilder();

            while (!AtEnd)
            {
                var character = Current;
                Advance();

                if (character == '"')
                {
                    return new Token(TokenKind.Text, builder.ToString(), start.Offset, start.Line, start.Column);
                }

                if (character != '\\')
                {
                    builder.Append(character);
                    continue;
                }

                if (AtEnd)
                {
                    throw new ValveKeyValuesParseException(
                        "Unterminated escape sequence",
                        start.Offset,
                        start.Line,
                        start.Column);
                }

                var escaped = Current;
                Advance();
                switch (escaped)
                {
                    case '\\':
                        builder.Append('\\');
                        break;
                    case '"':
                        builder.Append('"');
                        break;
                    case 'n':
                        builder.Append('\n');
                        break;
                    case 'r':
                        builder.Append('\r');
                        break;
                    case 't':
                        builder.Append('\t');
                        break;
                    default:
                        // Single backslashes occur in hand-edited legacy library paths. Retaining
                        // unknown escapes is safer than silently changing the path.
                        builder.Append('\\');
                        builder.Append(escaped);
                        break;
                }
            }

            throw new ValveKeyValuesParseException(
                "Unterminated quoted string",
                start.Offset,
                start.Line,
                start.Column);
        }

        private Token BareText()
        {
            var start = Location();
            var builder = new StringBuilder();

            while (!AtEnd &&
                   !char.IsWhiteSpace(Current) &&
                   Current is not '{' and not '}' and not '[' and not '"')
            {
                builder.Append(Current);
                Advance();
            }

            if (builder.Length == 0)
            {
                throw new ValveKeyValuesParseException(
                    $"Unexpected character '{Current}'",
                    start.Offset,
                    start.Line,
                    start.Column);
            }

            return new Token(TokenKind.Text, builder.ToString(), start.Offset, start.Line, start.Column);
        }

        private Token Condition()
        {
            var start = Location();
            var builder = new StringBuilder();
            Advance();

            while (!AtEnd && Current != ']')
            {
                builder.Append(Current);
                Advance();
            }

            if (AtEnd)
            {
                throw new ValveKeyValuesParseException(
                    "Unterminated condition",
                    start.Offset,
                    start.Line,
                    start.Column);
            }

            Advance();
            return new Token(TokenKind.Condition, builder.ToString(), start.Offset, start.Line, start.Column);
        }

        private Token SingleCharacter(TokenKind kind)
        {
            var token = Token(kind, Current.ToString());
            Advance();
            return token;
        }

        private Token Token(TokenKind kind, string value) =>
            new(kind, value, _offset, _line, _column);

        private (int Offset, int Line, int Column) Location() => (_offset, _line, _column);

        private char Current => text[_offset];

        private bool AtEnd => _offset >= text.Length;

        private char? PeekCharacter(int distance) =>
            _offset + distance < text.Length ? text[_offset + distance] : null;

        private void Advance()
        {
            if (AtEnd)
            {
                return;
            }

            if (text[_offset] == '\n')
            {
                _line++;
                _column = 1;
            }
            else
            {
                _column++;
            }

            _offset++;
        }
    }
}
