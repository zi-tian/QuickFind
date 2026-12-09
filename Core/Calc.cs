using System.Text.RegularExpressions;

namespace QuickFind.Core;

/// <summary>轻量算式计算器（递归下降解析，不使用 eval）。</summary>
public static class Calc
{
    private static readonly Regex Allowed = new(@"^[\d\s\.\+\-\*/%\(\)\^×÷]+$", RegexOptions.Compiled);
    private static readonly Regex HasDigit = new(@"\d", RegexOptions.Compiled);
    private static readonly Regex HasOp = new(@"[\+\-\*/%×÷\^]", RegexOptions.Compiled);

    public static string? TryEvaluate(string input)
    {
        var s = input.Trim();
        if (s.Length == 0 || s.Length > 60) return null;
        if (!Allowed.IsMatch(s) || !HasDigit.IsMatch(s) || !HasOp.IsMatch(s)) return null;

        var expr = s.Replace("×", "*").Replace("÷", "/").Replace("^", "**").Replace(" ", "");
        try
        {
            var parser = new Parser(expr);
            double v = parser.ParseExpression();
            parser.ExpectEnd();
            if (double.IsNaN(v) || double.IsInfinity(v)) return null;
            if (Math.Abs(v) < 1e15 && Math.Abs(v - Math.Round(v)) < 1e-10)
                return ((long)Math.Round(v)).ToString();
            return v.ToString("G10");
        }
        catch
        {
            return null;
        }
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;
        public Parser(string s) => _s = s;

        public double ParseExpression()
        {
            double v = ParseTerm();
            while (true)
            {
                Skip();
                if (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-'))
                {
                    char op = _s[_i++];
                    double rhs = ParseTerm();
                    v = op == '+' ? v + rhs : v - rhs;
                }
                else return v;
            }
        }

        private double ParseTerm()
        {
            double v = ParseUnary();
            while (true)
            {
                Skip();
                if (_i >= _s.Length) return v;
                char c = _s[_i];
                if (c == '*')
                {
                    if (_i + 1 < _s.Length && _s[_i + 1] == '*')
                    {
                        _i += 2;
                        v = Math.Pow(v, ParseUnary());
                        continue;
                    }
                    _i++;
                    v *= ParseUnary();
                }
                else if (c == '/')
                {
                    _i++;
                    double d = ParseUnary();
                    if (d == 0) throw new DivideByZeroException();
                    v /= d;
                }
                else if (c == '%')
                {
                    _i++;
                    double d = ParseUnary();
                    if (d == 0) throw new DivideByZeroException();
                    v %= d;
                }
                else return v;
            }
        }

        private double ParseUnary()
        {
            Skip();
            if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+'))
            {
                char op = _s[_i++];
                double v = ParseUnary();
                return op == '-' ? -v : v;
            }
            return ParsePrimary();
        }

        private double ParsePrimary()
        {
            Skip();
            if (_i >= _s.Length) throw new FormatException();
            if (_s[_i] == '(')
            {
                _i++;
                double v = ParseExpression();
                Skip();
                if (_i >= _s.Length || _s[_i] != ')') throw new FormatException();
                _i++;
                return v;
            }
            int start = _i;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
            if (start == _i) throw new FormatException();
            return double.Parse(_s.Substring(start, _i - start));
        }

        private void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }

        public void ExpectEnd()
        {
            Skip();
            if (_i != _s.Length) throw new FormatException();
        }
    }
}
