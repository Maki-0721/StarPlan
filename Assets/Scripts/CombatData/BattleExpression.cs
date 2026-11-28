using System;
using System.Globalization;

namespace StarPlan
{
    public sealed class BattleExpression
    {
        public const int MaxLength = 256;
        delegate float Node(Func<string, float> resolve, ref bool invalid);
        readonly Node root;

        BattleExpression(Node root) => this.root = root;

        public static BattleExpression Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException("表达式为空");
            if (text.Length > MaxLength) throw new FormatException("表达式最多 256 字");
            return new BattleExpression(new Parser(text).Parse());
        }

        public float Evaluate(Func<string, float> resolve, Action invalid = null)
        {
            bool badNumber = false;
            float value = root(resolve, ref badNumber);
            if (badNumber) invalid?.Invoke();
            return value;
        }

        static float Finite(float value, ref bool invalid)
        {
            if (!float.IsNaN(value) && !float.IsInfinity(value)) return value;
            invalid = true;
            return 0;
        }

        enum Operation { Or, And, Equal, NotEqual, Less, LessEqual, Greater, GreaterEqual, Add, Subtract, Multiply, Divide }

        static Node Binary(Node left, Operation operation, Node right) =>
            (Func<string, float> resolve, ref bool invalid) =>
            {
                float a = left(resolve, ref invalid);
                if (operation == Operation.And && a == 0) return 0;
                if (operation == Operation.Or && a != 0) return 1;
                float b = right(resolve, ref invalid);
                switch (operation)
                {
                    case Operation.Or:
                    case Operation.And: return b != 0 ? 1 : 0;
                    case Operation.Equal: return a == b ? 1 : 0;
                    case Operation.NotEqual: return a != b ? 1 : 0;
                    case Operation.Less: return a < b ? 1 : 0;
                    case Operation.LessEqual: return a <= b ? 1 : 0;
                    case Operation.Greater: return a > b ? 1 : 0;
                    case Operation.GreaterEqual: return a >= b ? 1 : 0;
                    case Operation.Add: return Finite(a + b, ref invalid);
                    case Operation.Subtract: return Finite(a - b, ref invalid);
                    case Operation.Multiply: return Finite(a * b, ref invalid);
                    default: return Finite(a / b, ref invalid);
                }
            };

        sealed class Parser
        {
            readonly string text;
            int cursor;

            internal Parser(string text) => this.text = text;

            internal Node Parse()
            {
                Node expression = Or();
                SkipWhitespace();
                if (cursor != text.Length) throw Error("无法识别的符号");
                return expression;
            }

            Node Or()
            {
                Node result = And();
                while (Take("||")) result = Binary(result, Operation.Or, And());
                return result;
            }

            Node And()
            {
                Node result = Equality();
                while (Take("&&")) result = Binary(result, Operation.And, Equality());
                return result;
            }

            Node Equality()
            {
                Node result = Comparison();
                while (true)
                {
                    if (Take("==")) result = Binary(result, Operation.Equal, Comparison());
                    else if (Take("!=")) result = Binary(result, Operation.NotEqual, Comparison());
                    else return result;
                }
            }

            Node Comparison()
            {
                Node result = Sum();
                while (true)
                {
                    if (Take("<=")) result = Binary(result, Operation.LessEqual, Sum());
                    else if (Take(">=")) result = Binary(result, Operation.GreaterEqual, Sum());
                    else if (Take("<")) result = Binary(result, Operation.Less, Sum());
                    else if (Take(">")) result = Binary(result, Operation.Greater, Sum());
                    else return result;
                }
            }

            Node Sum()
            {
                Node result = Product();
                while (true)
                {
                    if (Take("+")) result = Binary(result, Operation.Add, Product());
                    else if (Take("-")) result = Binary(result, Operation.Subtract, Product());
                    else return result;
                }
            }

            Node Product()
            {
                Node result = Unary();
                while (true)
                {
                    if (Take("*")) result = Binary(result, Operation.Multiply, Unary());
                    else if (Take("/")) result = Binary(result, Operation.Divide, Unary());
                    else return result;
                }
            }

            Node Unary()
            {
                if (Take("+")) return Unary();
                if (Take("-"))
                {
                    Node operand = Unary();
                    return (Func<string, float> resolve, ref bool invalid) => -operand(resolve, ref invalid);
                }
                if (Take("!"))
                {
                    Node operand = Unary();
                    return (Func<string, float> resolve, ref bool invalid) => operand(resolve, ref invalid) == 0 ? 1 : 0;
                }
                return Primary();
            }

            Node Primary()
            {
                if (Take("("))
                {
                    Node expression = Or();
                    if (!Take(")")) throw Error("缺少右括号");
                    return expression;
                }

                SkipWhitespace();
                if (cursor == text.Length) throw Error("缺少数值或变量");
                char first = text[cursor];
                if (char.IsDigit(first) || first == '.') return ReadNumber();
                if (!IdentifierStart(first)) throw Error("须为数值或变量");

                int start = cursor;
                ReadIdentifierPart();
                while (cursor < text.Length && text[cursor] == '.')
                {
                    cursor++;
                    if (cursor == text.Length || !IdentifierStart(text[cursor])) throw Error("小数点后缺少名称");
                    ReadIdentifierPart();
                }
                string name = text.Substring(start, cursor - start);
                if (string.Equals(name, "true", StringComparison.OrdinalIgnoreCase)) return Constant(1);
                if (string.Equals(name, "false", StringComparison.OrdinalIgnoreCase)) return Constant(0);
                return (Func<string, float> resolve, ref bool invalid) => Finite(resolve?.Invoke(name) ?? 0, ref invalid);
            }

            Node ReadNumber()
            {
                int start = cursor;
                ReadDigits();
                if (cursor < text.Length && text[cursor] == '.')
                {
                    cursor++;
                    ReadDigits();
                }
                if (cursor < text.Length && (text[cursor] == 'e' || text[cursor] == 'E'))
                {
                    cursor++;
                    if (cursor < text.Length && (text[cursor] == '+' || text[cursor] == '-')) cursor++;
                    ReadDigits();
                }

                string literal = text.Substring(start, cursor - start);
                if (!float.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ||
                    float.IsNaN(number) || float.IsInfinity(number))
                    throw Error("数值无法计算");
                return Constant(number);
            }

            static Node Constant(float value) => (Func<string, float> resolve, ref bool invalid) => value;

            void ReadDigits()
            {
                while (cursor < text.Length && char.IsDigit(text[cursor])) cursor++;
            }

            static bool IdentifierStart(char value) => char.IsLetter(value) || value == '_';

            void ReadIdentifierPart()
            {
                cursor++;
                while (cursor < text.Length && (IdentifierStart(text[cursor]) || char.IsDigit(text[cursor]))) cursor++;
            }

            bool Take(string token)
            {
                SkipWhitespace();
                if (cursor + token.Length > text.Length || string.CompareOrdinal(text, cursor, token, 0, token.Length) != 0)
                    return false;
                cursor += token.Length;
                return true;
            }

            void SkipWhitespace()
            {
                while (cursor < text.Length && char.IsWhiteSpace(text[cursor])) cursor++;
            }

            FormatException Error(string message) => new FormatException("第 " + (cursor + 1) + " 个字符：" + message);
        }
    }
}

