using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace My_clinic.Helpers
{
    /// <summary>
    /// مطابقة أسماء ملفات الصور (البانوراما) مع أسماء المرضى رغم اختلاف الكتابة:
    /// توحيد الأحرف (أ/إ/آ، ة/ه، ى/ي/ا في آخر الكلمة، حذف الهمزة والتشكيل والحروف المكررة وأل التعريف)،
    /// ثم مقارنة كل جزء من الاسم مع السماح بأخطاء إملائية (مسافة Levenshtein)، بغض النظر عن الترتيب.
    /// منطق خالص بدون واجهة أو قاعدة بيانات.
    /// </summary>
    public static class PanoramaMatcher
    {
        public sealed class Patient
        {
            public int Id { get; init; }
            public string Display { get; init; } = "";
            public string[] Tokens { get; init; } = Array.Empty<string>();
            /// <summary>أول جزء من الاسم الأول (الملفات تبدأ عادة بالاسم الأول)</summary>
            public string? First { get; init; }
            /// <summary>آخر جزء من الكنية</summary>
            public string? Last { get; init; }
            public HashSet<DateTime> VisitDays { get; } = new();
            /// <summary>نص البحث اليدوي (أجزاء الاسم الموحدة متصلة)</summary>
            public string SearchKey { get; init; } = "";
        }

        public sealed class Candidate
        {
            public Patient Patient { get; init; } = null!;
            public double Score { get; init; }
            public string Reason { get; init; } = "";
            public string Display => $"#{Patient.Id}   {Patient.Display}   ({Score:P0})";
        }

        public enum Level { Sure, Unsure, None }

        public sealed class Result
        {
            public string[] FileTokens { get; init; } = Array.Empty<string>();
            public List<Candidate> Candidates { get; init; } = new();
            public Level Level { get; init; }
        }

        /// <summary>أقل درجة لاعتبار المطابقة مؤكدة</summary>
        public const double SureScore = 0.9;
        /// <summary>الفرق المطلوب عن ثاني أفضل مريض حتى تكون مؤكدة</summary>
        public const double SureMargin = 0.15;
        /// <summary>أقل درجة لاقتراح مريض أصلاً</summary>
        public const double MinScore = 0.6;

        private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "pano", "panorama", "panoramic", "opg", "opt", "xray", "x", "ray", "img", "image", "scan", "dsc",
            "copy", "new", "final", "بانوراما", "بانورما", "بانوراميه", "صوره", "اشعه", "شعاعيه", "نسخه", "جديد"
        };

        // ---------------- التوحيد والتقطيع ----------------

        /// <summary>توحيد الأحرف العربية والأرقام وحذف التشكيل والتطويل والهمزة المنفردة</summary>
        public static string NormalizeLetters(string? text)
        {
            var sb = new StringBuilder((text ?? "").Length);
            foreach (char ch in (text ?? "").ToLowerInvariant())
            {
                char c = ch;
                if (c >= 'ً' && c <= 'ٟ' || c == 'ٰ' || c == 'ـ' || c == 'ء') continue;
                c = c switch
                {
                    'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                    'ة' => 'ه',
                    'ى' or 'ئ' => 'ي',
                    'ؤ' => 'و',
                    'ک' => 'ك',
                    'ی' => 'ي',
                    >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                    >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                    _ => c
                };
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>تقطيع اسم (ملف أو مريض) إلى أجزاء موحدة صالحة للمقارنة</summary>
        public static string[] Tokenize(string? text)
        {
            string s = NormalizeLetters(text);
            var raw = Regex.Split(s, @"[^\p{L}]+")   // الأرقام والرموز والتواريخ فواصل
                .Where(t => t.Length > 0)
                .ToList();

            var tokens = new List<string>();
            for (int i = 0; i < raw.Count; i++)
            {
                string t = raw[i];
                if (StopWords.Contains(t)) continue;
                // الأسماء المركبة: عبد القادر = عبدالقادر، أبو بكر = أبوبكر
                if ((t == "عبد" || t == "ابو") && i + 1 < raw.Count)
                {
                    t += raw[++i];
                }
                t = Canonical(t);
                if (t.Length < 2) continue;
                tokens.Add(t);
            }
            return tokens.ToArray();
        }

        private static string Canonical(string t)
        {
            // أل التعريف: الأسعد = أسعد
            if (t.StartsWith("ال") && t.Length > 4) t = t.Substring(2);
            // الحروف المكررة المتتالية: غزلانيي = غزلاني
            var sb = new StringBuilder(t.Length);
            foreach (char c in t)
                if (sb.Length == 0 || sb[^1] != c) sb.Append(c);
            t = sb.ToString();
            // آخر الكلمة: ذكرى/ذكرا/ذكري واحد، وولاء/ولا واحد (الهمزة حُذفت قبلها)
            if (t.Length > 2 && t[^1] == 'ا') t = t[..^1] + "ي";
            return t;
        }

        // ---------------- معلومات من اسم الملف ----------------

        private static readonly Regex FileNumberRegex =
            new(@"(?:#|رقم|ملف|اضباره|id|no)\s*[-_.:]?\s*(\d{1,7})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>رقم إضبارة صريح في اسم الملف (#125 أو رقم 125 أو id125)</summary>
        public static int? FileNumber(string fileName)
        {
            var m = FileNumberRegex.Match(NormalizeLetters(Path.GetFileNameWithoutExtension(fileName)));
            return m.Success && int.TryParse(m.Groups[1].Value, out int n) ? n : null;
        }

        private static readonly Regex DateRegex =
            new(@"(20\d{2}|19\d{2})[-_./]?(0[1-9]|1[0-2])[-_./]?(0[1-9]|[12]\d|3[01])", RegexOptions.CultureInvariant);

        /// <summary>تاريخ الصورة من اسم الملف (20261128 أو 2026-11-28)، وإلا null</summary>
        public static DateTime? DateFromName(string fileName)
        {
            var m = DateRegex.Match(NormalizeLetters(Path.GetFileNameWithoutExtension(fileName)));
            if (!m.Success) return null;
            return DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value, "yyyyMMdd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        }

        private static readonly Regex DateTimeRegex =
            new(@"(20\d{2}|19\d{2})[-_./]?(0[1-9]|1[0-2])[-_./]?(0[1-9]|[12]\d|3[01])[\sT_.-]*([01]\d|2[0-3])[-_.:]?([0-5]\d)(?:[-_.:]?([0-5]\d))?",
                RegexOptions.CultureInvariant);

        /// <summary>
        /// وقت التصوير من اسم الملف إذا كان فيه تاريخ وساعة
        /// (مثل "20261128 15-45-49" أو "20260808_172318")، وإلا null
        /// </summary>
        public static DateTime? DateTimeFromName(string fileName)
        {
            var m = DateTimeRegex.Match(NormalizeLetters(Path.GetFileNameWithoutExtension(fileName)));
            if (!m.Success) return null;
            string sec = m.Groups[6].Success ? m.Groups[6].Value : "00";
            return DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value
                    + m.Groups[4].Value + m.Groups[5].Value + sec, "yyyyMMddHHmmss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        }

        // ---------------- المريض ----------------

        public static Patient MakePatient(int id, string? fname, string? midname, string? lastname)
        {
            var first = Tokenize(fname);
            var mid = Tokenize(midname);
            var last = Tokenize(lastname);
            var all = first.Concat(mid).Concat(last).ToArray();
            return new Patient
            {
                Id = id,
                Display = string.Join(" ", new[] { fname, midname, lastname }
                    .Where(p => !string.IsNullOrWhiteSpace(p) && p.Trim() != "0").Select(p => p!.Trim())),
                Tokens = all,
                First = first.FirstOrDefault(),
                Last = last.LastOrDefault(),
                SearchKey = string.Join(" ", all)
            };
        }

        // ---------------- التشابه ----------------

        public static double Similarity(string a, string b)
        {
            if (a == b) return 1;
            int max = Math.Max(a.Length, b.Length);
            int min = Math.Min(a.Length, b.Length);
            if (max - min > 2) return 0;
            int d = Levenshtein(a, b);
            // الأسماء القصيرة: خطأ واحد يغيّر الاسم غالباً (علي/عمر)
            if (min <= 3) return d == 1 && max >= 4 ? 0.7 : 0;
            return Math.Max(0, 1 - (double)d / max);
        }

        private static int Levenshtein(string a, string b)
        {
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }
                (prev, cur) = (cur, prev);
            }
            return prev[b.Length];
        }

        /// <summary>
        /// درجة تطابق أجزاء اسم الملف مع المريض (0..1): كل جزء من الملف يُقابل أفضل جزء
        /// غير مستخدم من اسم المريض. يجب أن يظهر الاسم الأول للمريض في الملف، والكنية غالباً.
        /// </summary>
        public static double Score(string[] fileTokens, Patient p, out bool firstMatched, out bool lastMatched)
        {
            firstMatched = lastMatched = false;
            if (fileTokens.Length == 0 || p.Tokens.Length == 0) return 0;

            var pairs = new List<(int F, int P, double S)>();
            for (int f = 0; f < fileTokens.Length; f++)
                for (int q = 0; q < p.Tokens.Length; q++)
                {
                    double s = Similarity(fileTokens[f], p.Tokens[q]);
                    if (s > 0) pairs.Add((f, q, s));
                }

            var usedF = new HashSet<int>();
            var usedP = new HashSet<int>();
            double sum = 0;
            foreach (var pair in pairs.OrderByDescending(x => x.S))
            {
                if (usedF.Contains(pair.F) || usedP.Contains(pair.P)) continue;
                usedF.Add(pair.F); usedP.Add(pair.P);
                sum += pair.S;
                if (pair.S >= 0.75)
                {
                    if (p.Tokens[pair.P] == p.First && !firstMatched) firstMatched = true;
                    if (p.Tokens[pair.P] == p.Last) lastMatched = true;
                }
            }

            double score = sum / fileTokens.Length;
            if (!firstMatched) score *= 0.7;
            if (fileTokens.Length >= 2 && !lastMatched) score *= 0.85;
            if (fileTokens.Length == 1) score = Math.Min(score, 0.7);   // اسم واحد لا يكفي للتأكد
            return score;
        }

        /// <summary>أفضل المرضى لهذا الملف مع درجة الثقة</summary>
        public static Result Match(string fileName, string? dicomName, DateTime? imageDate,
                                   IReadOnlyList<Patient> patients, IReadOnlyDictionary<int, Patient> byId, int top = 5)
        {
            // رقم إضبارة صريح في الاسم
            if (FileNumber(fileName) is int number && byId.TryGetValue(number, out var exact))
            {
                return new Result
                {
                    FileTokens = Tokenize(Path.GetFileNameWithoutExtension(fileName)),
                    Level = Level.Sure,
                    Candidates = { new Candidate { Patient = exact, Score = 1, Reason = "رقم الإضبارة في اسم الملف" } }
                };
            }

            string source = !string.IsNullOrWhiteSpace(dicomName) ? dicomName.Replace('^', ' ') : Path.GetFileNameWithoutExtension(fileName);
            var tokens = Tokenize(source);
            if (tokens.Length == 0)
                return new Result { FileTokens = tokens, Level = Level.None };

            var scored = new List<Candidate>();
            foreach (var p in patients)
            {
                double s = Score(tokens, p, out _, out _);
                if (s < MinScore - 0.1) continue;
                string reason = "";
                // زيارة قريبة من تاريخ الصورة ترجّح بين المتشابهين
                if (imageDate is DateTime d && p.VisitDays.Any(v => Math.Abs((v - d.Date).TotalDays) <= 3))
                {
                    s = Math.Min(1, s + 0.05);
                    reason = "زيارة قريبة من تاريخ الصورة";
                }
                scored.Add(new Candidate { Patient = p, Score = s, Reason = reason });
            }

            var best = scored.Where(c => c.Score >= MinScore)
                .OrderByDescending(c => c.Score).ThenByDescending(c => c.Patient.Id)
                .Take(top).ToList();

            Level level = Level.None;
            if (best.Count > 0)
            {
                double second = best.Count > 1 ? best[1].Score : 0;
                level = best[0].Score >= SureScore && best[0].Score - second >= SureMargin ? Level.Sure : Level.Unsure;
            }
            return new Result { FileTokens = tokens, Candidates = best, Level = level };
        }
    }
}
