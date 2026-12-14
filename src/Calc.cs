using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MacDock
{
    // Calculadora y conversiones propias: sin DataTable, sin Eval y sin red.
    static class Calc
    {
        public static string Try(string q)
        {
            if (string.IsNullOrEmpty(q)) return null;
            string u = Units(q);
            if (u != null) return u;
            string e = Normalize(q);
            if (e == null) return null;
            try
            {
                var p = new Parser(e);
                double d = p.Expr();
                p.End();
                if (double.IsNaN(d) || double.IsInfinity(d)) return null;
                return Fmt(d);
            }
            catch { return null; }
        }

        static string Fmt(double d)
        {
            d = Math.Round(d, 10);
            if (d == Math.Truncate(d) && Math.Abs(d) < 9.2e18) return ((long)d).ToString(CultureInfo.InvariantCulture);
            return d.ToString("0.##########", CultureInfo.InvariantCulture);
        }

        static string Normalize(string q)
        {
            var sb = new System.Text.StringBuilder(q.Length);
            bool digit = false, op = false;
            foreach (char c in q)
            {
                char x = c;
                if (c == '×' || c == 'x' || c == 'X') x = '*';
                else if (c == '÷') x = '/';
                else if (c == '−' || c == '–') x = '-';
                else if (c == ',') x = '.';
                else if (c == ' ') { sb.Append(c); continue; }
                if (x >= '0' && x <= '9') digit = true;
                else if ("+-*/%^().".IndexOf(x) >= 0) op = true;
                else return null;
                sb.Append(x);
            }
            if (!digit || !op) return null;
            return sb.ToString();
        }

        sealed class Parser
        {
            readonly string s; int i;
            public Parser(string text) { s = text; }
            void Ws() { while (i < s.Length && s[i] == ' ') i++; }
            public void End() { Ws(); if (i != s.Length) throw new FormatException(); }

            public double Expr()
            {
                double v = Term();
                while (true)
                {
                    Ws();
                    if (i >= s.Length) return v;
                    if (s[i] == '+') { i++; v += Term(); }
                    else if (s[i] == '-') { i++; v -= Term(); }
                    else return v;
                }
            }

            double Term()
            {
                double v = Unary();
                while (true)
                {
                    Ws();
                    if (i >= s.Length) return v;
                    if (s[i] == '*') { i++; v *= Unary(); }
                    else if (s[i] == '/')
                    {
                        i++;
                        double d = Unary();
                        if (d == 0) throw new DivideByZeroException();
                        v /= d;
                    }
                    else return v;
                }
            }

            double Unary()
            {
                Ws();
                if (i < s.Length && s[i] == '+') { i++; return Unary(); }
                if (i < s.Length && s[i] == '-') { i++; return -Unary(); }
                return Power();
            }

            double Power()
            {
                double v = Postfix();
                Ws();
                if (i < s.Length && s[i] == '^') { i++; return Math.Pow(v, Unary()); }
                return v;
            }

            double Postfix()
            {
                double v = Primary();
                Ws();
                while (i < s.Length && s[i] == '%') { i++; v /= 100.0; Ws(); }
                return v;
            }

            double Primary()
            {
                Ws();
                if (i < s.Length && s[i] == '(')
                {
                    i++;
                    double v = Expr();
                    Ws();
                    if (i >= s.Length || s[i] != ')') throw new FormatException();
                    i++;
                    return v;
                }
                int start = i;
                while (i < s.Length && ((s[i] >= '0' && s[i] <= '9') || s[i] == '.')) i++;
                if (i == start) throw new FormatException();
                double d;
                if (!double.TryParse(s.Substring(start, i - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d))
                    throw new FormatException();
                return d;
            }
        }

        // ---------- unidades ----------
        static readonly Regex UnitQuery = new Regex(
            @"^\s*([+-]?\d+(?:[.,]\d+)?)\s*([a-z°áéíóúüñ]+)\s*(?:to|a|en|->|>|=)\s*([a-z°áéíóúüñ]+)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Dictionary<string, double> Length = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly Dictionary<string, double> Mass = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly Dictionary<string, double> Volume = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly Dictionary<string, double> Data = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly Dictionary<string, double> Speed = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly Dictionary<string, double> Time = new Dictionary<string, double>(StringComparer.Ordinal);

        static Calc() { BuildFactors(); }

        static void BuildFactors()
        {
            // longitud (base: metro)
            Add(Length, 0.001, "mm", "milimetro", "milimetros");
            Add(Length, 0.01, "cm", "centimetro", "centimetros");
            Add(Length, 1, "m", "metro", "metros");
            Add(Length, 1000, "km", "kilometro", "kilometros");
            Add(Length, 0.0254, "in", "pulgada", "pulgadas");
            Add(Length, 0.3048, "ft", "pie", "pies");
            Add(Length, 0.9144, "yd", "yarda", "yardas");
            Add(Length, 1609.344, "mi", "milla", "millas");
            // masa (base: kilogramo)
            Add(Mass, 0.000001, "mg", "miligramo", "miligramos");
            Add(Mass, 0.001, "g", "gramo", "gramos");
            Add(Mass, 1, "kg", "kilo", "kilos");
            Add(Mass, 1000, "t", "tonelada", "toneladas");
            Add(Mass, 0.028349523125, "oz", "onza", "onzas");
            Add(Mass, 0.45359237, "lb", "libra", "libras");
            // volumen (base: litro)
            Add(Volume, 0.001, "ml", "mililitro", "mililitros");
            Add(Volume, 1, "l", "litro", "litros");
            Add(Volume, 3.785411784, "gal", "galon", "galones");
            Add(Volume, 0.946352946, "qt", "cuarto", "cuartos");
            Add(Volume, 0.473176473, "pt", "pinta", "pintas");
            Add(Volume, 0.2365882365, "cup", "taza", "tazas");
            Add(Volume, 0.0295735295625, "floz");
            // datos (base: byte)
            Add(Data, 0.125, "bit", "bits");
            Add(Data, 1, "byte", "bytes", "b");
            Add(Data, 1000, "kb", "kilobyte", "kilobytes");
            Add(Data, 1024, "kib");
            Add(Data, 1e6, "mb", "megabyte", "megabytes");
            Add(Data, 1048576, "mib");
            Add(Data, 1e9, "gb", "gigabyte", "gigabytes");
            Add(Data, 1073741824, "gib");
            Add(Data, 1e12, "tb", "terabyte", "terabytes");
            Add(Data, 1099511627776.0, "tib");
            // velocidad (base: metro por segundo)
            Add(Speed, 1, "mps");
            Add(Speed, 1 / 3.6, "kmh", "kph");
            Add(Speed, 0.44704, "mph");
            Add(Speed, 0.5144444444444445, "kn", "nudo", "nudos");
            // tiempo (base: segundo)
            Add(Time, 1, "s", "seg", "segs", "segundo", "segundos");
            Add(Time, 60, "min", "mins", "minuto", "minutos");
            Add(Time, 3600, "h", "hr", "horas", "hora");
            Add(Time, 86400, "d", "dia", "dias");
        }

        static bool TryFactor(string u, out double f, out int dim)
        {
            if (Length.TryGetValue(u, out f)) { dim = 1; return true; }
            if (Mass.TryGetValue(u, out f)) { dim = 2; return true; }
            if (Volume.TryGetValue(u, out f)) { dim = 3; return true; }
            if (Data.TryGetValue(u, out f)) { dim = 4; return true; }
            if (Speed.TryGetValue(u, out f)) { dim = 5; return true; }
            if (Time.TryGetValue(u, out f)) { dim = 6; return true; }
            dim = 0; return false;
        }

        static void Add(Dictionary<string, double> d, double f, params string[] names)
        {
            foreach (var n in names) d[n] = f;
        }

        static string Fold(string s)
        {
            return s.Replace('á', 'a').Replace('é', 'e').Replace('í', 'i')
                    .Replace('ó', 'o').Replace('ú', 'u').Replace('ü', 'u');
        }

        static string Units(string q)
        {
            string text = q.Replace('−', '-').Replace('–', '-');
            var m = UnitQuery.Match(text);
            if (!m.Success) return null;
            double v = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            string a = Fold(m.Groups[2].Value.ToLowerInvariant()).Replace("°", "");
            string b = Fold(m.Groups[3].Value.ToLowerInvariant()).Replace("°", "");
            double r;
            if (IsTemp(a) && IsTemp(b)) r = FromKelvin(ToKelvin(v, a), b);
            else
            {
                double fa, fb; int da, db;
                if (!TryFactor(a, out fa, out da) || !TryFactor(b, out fb, out db) || da != db) return null;
                r = v * fa / fb;
            }
            if (double.IsNaN(r) || double.IsInfinity(r)) return null;
            return Math.Round(r, 6).ToString("0.######", CultureInfo.InvariantCulture) + " " + m.Groups[3].Value;
        }

        static bool IsTemp(string u) { return u == "c" || u == "f" || u == "k" || u == "celsius" || u == "fahrenheit" || u == "kelvin" || u == "centigrados"; }

        static double ToKelvin(double v, string u)
        {
            if (u == "f" || u == "fahrenheit") return (v - 32) * 5 / 9 + 273.15;
            if (u == "k" || u == "kelvin") return v;
            return v + 273.15;
        }

        static double FromKelvin(double v, string u)
        {
            if (u == "f" || u == "fahrenheit") return (v - 273.15) * 9 / 5 + 32;
            if (u == "k" || u == "kelvin") return v;
            return v - 273.15;
        }
    }
}
