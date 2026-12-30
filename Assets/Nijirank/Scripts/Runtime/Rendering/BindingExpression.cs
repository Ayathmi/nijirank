using System;
using System.Collections.Generic;
using System.Globalization;
using Nijirank.Tracking;

namespace Nijirank.Rendering
{
    /// <summary>Numeric subset of NijiExpose ExpressionBinding. Parsing and delegate creation
    /// run once at load time. Evaluating a binding requires no scripting runtime or dynamic IL.</summary>
    public sealed class BindingExpression
    {
        delegate double Sample(FaceFrame frame, float time);
        readonly Sample _sample;

        public BindingExpression(string text) => _sample = new Parser(text).Compile();

        // The caller applies the parameter's min/max range and dampening.
        public float Evaluate(FaceFrame frame, float time) => (float)_sample(frame, time);

        sealed class Parser
        {
            static readonly Dictionary<string, FaceChannel> Channels = BuildChannels();
            readonly string _text;
            int _cursor, _depth, _terms;

            public Parser(string text)
            {
                _text = text ?? throw new ArgumentNullException(nameof(text));
                if (text.Length > 4096) throw Error("Expression too long");
            }

            static Dictionary<string, FaceChannel> BuildChannels()
            {
                var channels = new Dictionary<string, FaceChannel>(StringComparer.OrdinalIgnoreCase);
                foreach (FaceChannel channel in Enum.GetValues(typeof(FaceChannel)))
                {
                    var key = channel.ToString();
                    channels.Add(key, channel);
                    if (key.EndsWith("Left", StringComparison.Ordinal))
                        channels.Add(key.Substring(0, key.Length - 4) + "_L", channel);
                    if (key.EndsWith("Right", StringComparison.Ordinal))
                        channels.Add(key.Substring(0, key.Length - 5) + "_R", channel);
                }
                return channels;
            }

            public Sample Compile()
            {
                var result = Expression();
                Space();
                if (_cursor != _text.Length) throw Error("Unexpected input");
                return result;
            }

            Sample Expression()
            {
                if (++_depth > 48) throw Error("Nesting limit exceeded");
                var left = Sum();
                // A comparison is allowed only as a numeric conditional. In Lua, even 0
                // is truthy, so a numeric true arm always wins when the comparison passes.
                if (Take(">="))
                {
                    var right = Sum();
                    Require("and");
                    var yes = Sum();
                    Require("or");
                    var no = Sum();
                    _depth--;
                    return (frame, time) => left(frame, time) >= right(frame, time)
                        ? yes(frame, time) : no(frame, time);
                }
                _depth--;
                return left;
            }

            Sample Sum()
            {
                var result = Product();
                while (true)
                {
                    var left = result;
                    if (Take("+"))
                    {
                        var right = Product();
                        result = (f, t) => left(f, t) + right(f, t);
                    }
                    else if (Take("-"))
                    {
                        var right = Product();
                        result = (f, t) => left(f, t) - right(f, t);
                    }
                    else return result;
                }
            }

            Sample Product()
            {
                var result = Factor();
                while (true)
                {
                    var left = result;
                    if (Take("*"))
                    {
                        var right = Factor();
                        result = (f, t) => left(f, t) * right(f, t);
                    }
                    else if (Take("/"))
                    {
                        var right = Factor();
                        result = (f, t) => left(f, t) / right(f, t);
                    }
                    else return result;
                }
            }

            Sample Factor()
            {
                if (++_terms > 256) throw Error("Too many terms");
                bool negative = Take("-");
                Sample value;
                Space();
                if (Take("("))
                {
                    value = Expression();
                    Require(")");
                }
                else if (char.IsDigit(Current) || Current == '.') value = Number();
                else value = Call();
                return negative ? (f, t) => -value(f, t) : value;
            }

            Sample Number()
            {
                int start = _cursor;
                while (char.IsDigit(Current) || Current == '.') _cursor++;
                if (Current == 'e' || Current == 'E')
                {
                    _cursor++;
                    if (Current == '+' || Current == '-') _cursor++;
                    while (char.IsDigit(Current)) _cursor++;
                }
                if (!double.TryParse(_text.Substring(start, _cursor - start), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double number) || double.IsInfinity(number))
                    throw Error("Invalid number");
                return (f, t) => number;
            }

            Sample Call()
            {
                string name = Identifier();
                Require("(");
                Sample result;
                switch (name)
                {
                    case "time": result = (f, t) => t; break;
                    case "YAW": case "PITCH": case "ROLL":
                    case "BONE_X": case "BONE_Y": case "BONE_Z": case "BLEND":
                        result = Input(name, QuotedName());
                        break;
                    default:
                        var a = Expression();
                        if (name == "max" || name == "clamp")
                        {
                            Require(",");
                            var b = Expression();
                            if (name == "max") result = (f, t) => Math.Max(a(f, t), b(f, t));
                            else
                            {
                                Require(",");
                                var c = Expression();
                                result = (f, t) => Math.Max(b(f, t), Math.Min(a(f, t), c(f, t)));
                            }
                        }
                        else result = name switch
                        {
                            "sin" => (f, t) => Math.Sin(a(f, t)),
                            "cos" => (f, t) => Math.Cos(a(f, t)),
                            "tanh" => (f, t) => Math.Tanh(a(f, t)),
                            "sign" => (f, t) => Math.Sign(a(f, t)),
                            "abs" => (f, t) => Math.Abs(a(f, t)),
                            "degrees" => (f, t) => a(f, t) * (180.0 / Math.PI),
                            _ => throw Error($"Unknown function '{name}'")
                        };
                        break;
                }
                Require(")");
                return result;
            }

            Sample Input(string name, string key)
            {
                if (name == "BLEND")
                {
                    // These three aliases belong to LLF. VTS already supplies head angles
                    // through the Head bone; adding them twice would double its movement.
                    if (key == "headYaw" || key == "headPitch" || key == "headRoll") return (f, t) => 0;
                    if (!Channels.TryGetValue(key, out var channel)) throw Error($"Unknown channel '{key}'");
                    return (f, t) => f[channel];
                }
                if (key != "Head") throw Error($"Unknown bone '{key}'");
                return name switch
                {
                    "YAW" => (f, t) => f.RotationDegrees.x,
                    "PITCH" => (f, t) => f.RotationDegrees.y,
                    "ROLL" => (f, t) => f.RotationDegrees.z,
                    "BONE_X" => (f, t) => -f.Position.x,
                    "BONE_Y" => (f, t) => f.Position.y,
                    "BONE_Z" => (f, t) => f.Position.z,
                    _ => throw Error($"Unknown input '{name}'")
                };
            }

            string QuotedName()
            {
                Space();
                char quote = Current;
                if (quote != '\'' && quote != '"') throw Error("Expected quoted name");
                _cursor++;
                string key = Identifier();
                if (Current != quote) throw Error("Invalid name");
                _cursor++;
                return key;
            }

            string Identifier()
            {
                int start = _cursor;
                while (char.IsLetterOrDigit(Current) || Current == '_') _cursor++;
                if (_cursor == start) throw Error("Expected identifier");
                return _text.Substring(start, _cursor - start);
            }

            char Current => _cursor < _text.Length ? _text[_cursor] : '\0';
            void Space() { while (char.IsWhiteSpace(Current)) _cursor++; }

            bool Take(string token)
            {
                Space();
                if (string.CompareOrdinal(_text, _cursor, token, 0, token.Length) != 0) return false;
                _cursor += token.Length;
                return true;
            }

            void Require(string token)
            {
                if (!Take(token)) throw Error($"Expected '{token}'");
            }

            FormatException Error(string message) =>
                new FormatException($"ExpressionBinding at {_cursor}: {message}.");
        }
    }
}
