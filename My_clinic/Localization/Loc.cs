using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;

namespace My_clinic.Localization
{
    /// <summary>
    /// تبديل لغة الواجهة بين العربية والإنجليزية.
    /// النصوص في الكود والواجهات تبقى عربية؛ في الوضع الإنجليزي تُترجم عند العرض فقط
    /// (TextBlock / AccessText / عنوان النافذة / الرسائل) من القاموس Localization/en.tsv،
    /// ويُقلب اتجاه الواجهة إلى اليسار لليمين. القيم المخزنة والمقارنات في الكود لا تتأثر.
    /// تغيير اللغة يتطلب إعادة تشغيل البرنامج.
    /// </summary>
    public static class Loc
    {
        public const string Arabic = "ar";
        public const string English = "en";

        private static readonly string SettingsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "language.txt");

        public static string Language { get; } = ReadLanguage();
        public static bool IsEnglish => Language == English;

        /// <summary>يبقي العنصر وكل ما بداخله من اليمين لليسار حتى في الوضع الإنجليزي (مثل خريطة الأسنان).</summary>
        public static readonly DependencyProperty KeepRtlProperty = DependencyProperty.RegisterAttached(
            "KeepRtl", typeof(bool), typeof(Loc),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
        public static bool GetKeepRtl(DependencyObject d) => (bool)d.GetValue(KeepRtlProperty);
        public static void SetKeepRtl(DependencyObject d, bool value) => d.SetValue(KeepRtlProperty, value);

        private static string ReadLanguage()
        {
            try
            {
                if (File.Exists(SettingsFile) && File.ReadAllText(SettingsFile).Trim() == English)
                    return English;
            }
            catch { }
            return Arabic;
        }

        public static void SaveLanguage(string language)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, language == English ? English : Arabic);
        }

        /// <summary>يحفظ اللغة ويعيد تشغيل البرنامج بعد إغلاقه.</summary>
        public static void SwitchLanguageAndRestart(string language)
        {
            SaveLanguage(language);
            var exe = Environment.ProcessPath;
            if (exe != null)
                Application.Current.Exit += (_, _) =>
                {
                    try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); } catch { }
                };
            Application.Current.Shutdown();
        }

        // ───────────────────────── القاموس ─────────────────────────

        private sealed class Pattern
        {
            public required Regex Regex;
            public required string Anchor;      // أطول جزء ثابت (فحص سريع قبل الـ Regex)
            public required int[] GroupOf;      // رقم المتغير {n} لكل مجموعة
            public required string Template;    // الترجمة مع {n}
        }

        private static readonly Regex Placeholder = new(@"\{(\d+)(?::[^}]*)?\}", RegexOptions.Compiled);
        private static readonly Regex ArabicChar = new(@"[؀-ۿ]", RegexOptions.Compiled);

        private static Dictionary<string, string>? _exact;
        private static List<Pattern>? _patterns;
        private static Regex? _fragments;
        private static readonly ConcurrentDictionary<(string, bool), string> Cache = new();
        private static readonly object LoadLock = new();

        private static void EnsureLoaded()
        {
            if (_exact != null) return;
            lock (LoadLock)
            {
                if (_exact != null) return;
                var exact = new Dictionary<string, string>(StringComparer.Ordinal);
                var patterns = new List<Pattern>();
                void Add(string ar, string en)
                {
                    if (ar.Length == 0 || !ArabicChar.IsMatch(ar) || !exact.TryAdd(ar, en)) return;
                    if (Placeholder.IsMatch(ar))
                    {
                        var p = BuildPattern(ar, en);
                        if (p != null) patterns.Add(p);
                    }
                }
                try
                {
                    var asm = Assembly.GetExecutingAssembly();
                    var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("en.tsv", StringComparison.OrdinalIgnoreCase));
                    if (name != null)
                    {
                        using var reader = new StreamReader(asm.GetManifestResourceStream(name)!, Encoding.UTF8);
                        string? line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (line.Length == 0 || line[0] == '#') continue;
                            int tab = line.IndexOf('\t');
                            if (tab <= 0) continue;
                            string ar = Unescape(line[..tab]).Trim();
                            string en = Unescape(line[(tab + 1)..]);
                            Add(ar, en);

                            // كل سطر من رسالة متعددة الأسطر يصبح مدخلاً مستقلاً أيضاً،
                            // لأن الكود كثيراً ما يركّب الرسالة نفسها من أسطر منفصلة
                            var arLines = ar.Split('\n');
                            var enLines = en.Split('\n');
                            if (arLines.Length > 1 && arLines.Length == enLines.Length)
                                for (int i = 0; i < arLines.Length; i++)
                                    Add(arLines[i].Trim(), enLines[i].Trim());
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Loc: failed to load dictionary: " + ex.Message);
                }

                // الأكثر تحديداً (نص ثابت أطول) أولاً
                patterns.Sort((a, b) => b.Anchor.Length.CompareTo(a.Anchor.Length));

                var fragmentKeys = exact.Keys
                    .Where(k => k.Length >= 2 && !Placeholder.IsMatch(k) && ArabicChar.IsMatch(k) && k.IndexOf('\n') < 0)
                    .OrderByDescending(k => k.Length)
                    .Select(Regex.Escape)
                    .ToList();
                _fragments = fragmentKeys.Count == 0 ? null :
                    new Regex(@"(?<![؀-ۿ])(?:" + string.Join("|", fragmentKeys) + @")(?![؀-ۿ])",
                              RegexOptions.Compiled | RegexOptions.CultureInvariant);
                _patterns = patterns;
                _exact = exact;
            }
        }

        private static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char c = s[++i];
                    sb.Append(c switch { 'n' => '\n', 't' => '\t', _ => c });
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static Pattern? BuildPattern(string ar, string en)
        {
            var groups = new List<int>();
            var regex = new StringBuilder("^");
            string anchor = "";
            int last = 0;
            foreach (Match m in Placeholder.Matches(ar))
            {
                string literal = ar[last..m.Index];
                if (literal.Trim().Length > anchor.Trim().Length) anchor = literal;
                regex.Append(Regex.Escape(literal)).Append("(.*?)");
                groups.Add(int.Parse(m.Groups[1].Value));
                last = m.Index + m.Length;
            }
            string tail = ar[last..];
            if (tail.Trim().Length > anchor.Trim().Length) anchor = tail;
            regex.Append(Regex.Escape(tail)).Append('$');
            anchor = anchor.Trim();
            if (!ArabicChar.IsMatch(anchor)) return null; // نمط بلا نص عربي ثابت قد يطابق أي شيء
            return new Pattern
            {
                Regex = new Regex(regex.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant),
                Anchor = anchor,
                GroupOf = groups.ToArray(),
                Template = en
            };
        }

        // ترجمات بيانات من قاعدة البيانات (أسماء أصناف قوائم الأسعار: name → name_en).
        // لها الأولوية على القاموس، وتُترجم أيضاً داخل نصوص البيانات (مثل "حشوة املغم end stage")
        private static Dictionary<string, string> _data = new(StringComparer.Ordinal);
        private static Regex? _dataFragments;

        /// <summary>الترجمة الإنجليزية الموجودة في القاموس لهذا النص بالضبط (بغض النظر عن لغة الواجهة).</summary>
        public static string? Lookup(string arabic)
        {
            EnsureLoaded();
            return _exact!.TryGetValue(arabic.Trim(), out var en) && en.Length > 0 ? en : null;
        }

        /// <summary>يستبدل ترجمات البيانات بالقائمة المعطاة (تُستدعى بعد تحميل/تعديل قوائم الأسعار).</summary>
        public static void SetDataTranslations(IEnumerable<KeyValuePair<string, string>> pairs)
        {
            var data = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (ar, en) in pairs)
            {
                string key = ar.Trim();
                if (key.Length > 0 && !string.IsNullOrWhiteSpace(en) && ArabicChar.IsMatch(key))
                    data[key] = en.Trim();
            }
            var keys = data.Keys.Where(k => k.Length >= 2 && k.IndexOf('\n') < 0)
                                .OrderByDescending(k => k.Length).Select(Regex.Escape).ToList();
            _dataFragments = keys.Count == 0 ? null :
                new Regex(@"(?<![؀-ۿ])(?:" + string.Join("|", keys) + @")(?![؀-ۿ])",
                          RegexOptions.CultureInvariant);
            _data = data;
            _reverse = null;
            Cache.Clear();
        }

        private static Dictionary<string, string>? _reverse;

        /// <summary>
        /// نص بيانات (اسم معالجة/جلسة) كما يُعرض في خانة تعديل: بالإنجليزية في الوضع الإنجليزي.
        /// يُستخدم لملء TextBox/ComboBox القابلة للكتابة، لأن الترجمة التلقائية لا تشمل خانات الكتابة.
        /// </summary>
        public static string Data(string? text) => IsEnglish ? Translate(text, false) : text ?? "";

        /// <summary>
        /// عكس <see cref="Data"/> قبل الحفظ: إن كان النص هو ترجمة اسم معروف دون تعديل يُحفظ الاسم العربي الأصلي
        /// (فتبقى البيانات موحّدة وتظهر بالعربية أو بالإنجليزية حسب اللغة). النص الذي كتبه المستخدم بنفسه يُحفظ كما هو.
        /// يدعم "اسم end stage" و"اسم + اسم".
        /// </summary>
        public static string ToStored(string? shown)
        {
            if (string.IsNullOrWhiteSpace(shown) || !IsEnglish) return shown ?? "";
            EnsureLoaded();
            var reverse = _reverse;
            if (reverse == null)
            {
                reverse = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (ar, en) in _data) reverse.TryAdd(en.Trim(), ar);
                foreach (var (ar, en) in _exact!)
                    if (en.Length > 0 && !Placeholder.IsMatch(ar) && ar.IndexOf('\n') < 0) reverse.TryAdd(en.Trim(), ar);
                _reverse = reverse;
            }

            string s = shown.Trim();
            if (reverse.TryGetValue(s, out var arabic)) return arabic;

            if (s.Contains(" + "))
                return string.Join(" + ", s.Split(" + ").Select(part => ToStored(part)));

            const string endStage = "end stage";
            if (s.Length > endStage.Length && s.EndsWith(endStage, StringComparison.OrdinalIgnoreCase))
            {
                string head = s[..^endStage.Length].TrimEnd();
                if (reverse.TryGetValue(head, out arabic)) return arabic + " " + s[^endStage.Length..];
            }
            return shown.Trim();
        }

        /// <summary>يمنع ترجمة TextBlock معيّن (مثل عمود الاسم العربي الأصلي في الإعدادات).</summary>
        public static readonly DependencyProperty RawProperty = DependencyProperty.RegisterAttached(
            "Raw", typeof(bool), typeof(Loc), new PropertyMetadata(false));
        public static bool GetRaw(DependencyObject d) => (bool)d.GetValue(RawProperty);
        public static void SetRaw(DependencyObject d, bool value) => d.SetValue(RawProperty, value);

        /// <summary>ترجمة نص للعرض (في الوضع العربي يعيده كما هو).</summary>
        public static string T(string? text) => IsEnglish ? Translate(text, true) : text ?? "";

        /// <summary>هل النص المعروض يساوي هذا النص العربي (أو ترجمته)؟</summary>
        public static bool Is(string? shown, string arabic) => shown == arabic || (IsEnglish && shown == Translate(arabic, true));

        /// <param name="allowFragments">ترجمة الكلمات والعبارات المعروفة داخل نص أطول.
        /// يُعطَّل لبيانات قاعدة البيانات (أسماء، ملاحظات) حتى لا تُترجم أجزاء منها.</param>
        internal static string Translate(string? text, bool allowFragments)
        {
            if (string.IsNullOrEmpty(text) || !ArabicChar.IsMatch(text)) return text ?? "";
            if (Cache.TryGetValue((text, allowFragments), out var cached)) return cached;
            EnsureLoaded();

            string result = TranslateCore(text, allowFragments);
            if (Cache.Count > 20000) Cache.Clear();
            Cache[(text, allowFragments)] = result;
            return result;
        }

        private static string TranslateCore(string text, bool allowFragments)
        {
            int start = 0, end = text.Length;
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
            string core = text[start..end];
            string lead = text[..start], trail = text[end..];

            if (_data.TryGetValue(core, out var data)) return lead + data + trail;
            if (_exact!.TryGetValue(core, out var exact)) return lead + exact + trail;

            foreach (var p in _patterns!)
            {
                if (core.IndexOf(p.Anchor, StringComparison.Ordinal) < 0) continue;
                var m = p.Regex.Match(core);
                if (!m.Success) continue;
                string translated = Placeholder.Replace(p.Template, ph =>
                {
                    int n = int.Parse(ph.Groups[1].Value);
                    int gi = Array.IndexOf(p.GroupOf, n);
                    // القيمة المتغيرة بيانات (اسم مريض، اسم معالجة...): ترجمة كاملة فقط، بدون أجزاء
                    return gi >= 0 ? Translate(m.Groups[gi + 1].Value, false) : ph.Value;
                });
                return lead + translated + trail;
            }

            // نص متعدد الأسطر مركّب من أجزاء: ترجمة كل سطر على حدة
            if (core.IndexOf('\n') >= 0)
            {
                var lines = core.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                    lines[i] = Translate(lines[i].TrimEnd('\r'), allowFragments);
                return lead + string.Join("\n", lines) + trail;
            }

            string result = core;
            // أسماء المعالجات من قاعدة البيانات داخل نص أطول (مثل "حشوة املغم end stage" أو "قلع - 15000")
            if (_dataFragments != null)
            {
                var dataMap = _data;
                result = _dataFragments.Replace(result, m => dataMap.TryGetValue(m.Value, out var en) ? en : m.Value);
            }
            if (allowFragments && _fragments != null)
                result = _fragments.Replace(result, m => _exact[m.Value]);

            return ReferenceEquals(result, core) ? text : lead + result + trail;
        }

        // ───────────────────────── ربط الواجهة ─────────────────────────

        /// <summary>يُستدعى مرة واحدة عند بدء البرنامج.</summary>
        public static void Initialize()
        {
            if (!IsEnglish) return;
            EnsureLoaded();
            // WPF لا يبث Loaded إلا للعناصر التي لها معالج خاص بها، لذلك نعتمد على SizeChanged:
            // يصل لكل عنصر عند أول تخطيط له (ومنها عناصر القوالب والعناصر المضافة من الكود)
            var handler = new RoutedEventHandler((s, _) => Attach((FrameworkElement)s));
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.SizeChangedEvent, handler, true);
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent, handler, true);
        }

        // ربط النص بخاصية مرفقة (العنصر مع نفسه) لمعرفة أي تغيير لاحق من الكود أو من البيانات
        // دون مراجع ثابتة تمنع تحرير النوافذ المغلقة من الذاكرة
        private static readonly DependencyProperty WatchProperty = DependencyProperty.RegisterAttached(
            "Watch", typeof(string), typeof(Loc),
            new PropertyMetadata(null, (d, _) => { if (d is FrameworkElement fe) TranslateElement(fe); }));

        private static void Attach(FrameworkElement fe)
        {
            FixFlowDirection(fe);

            var watched = fe switch
            {
                TextBlock => TextBlock.TextProperty,
                AccessText => AccessText.TextProperty,
                Window => Window.TitleProperty,
                TextBox tb when tb.IsReadOnly => TextBox.TextProperty,
                _ => null
            };
            if (watched == null) return;

            if (BindingOperations.GetBindingExpressionBase(fe, WatchProperty) == null)
                BindingOperations.SetBinding(fe, WatchProperty,
                    new Binding { Path = new PropertyPath(watched), Source = fe, Mode = BindingMode.OneWay });
            TranslateElement(fe);
        }

        private static void FixFlowDirection(FrameworkElement fe)
        {
            if (fe.FlowDirection != FlowDirection.RightToLeft || GetKeepRtl(fe)) return;
            var source = DependencyPropertyHelper.GetValueSource(fe, FrameworkElement.FlowDirectionProperty).BaseValueSource;
            if (source is BaseValueSource.Inherited or BaseValueSource.Default) return;
            fe.SetCurrentValue(FrameworkElement.FlowDirectionProperty, FlowDirection.LeftToRight);
        }

        private static void TranslateElement(FrameworkElement fe)
        {
            switch (fe)
            {
                case TextBlock tb:
                    TranslateTextBlock(tb);
                    break;
                case AccessText at:
                    SetIfChanged(at, AccessText.TextProperty, at.Text, true);
                    break;
                case Window w:
                    SetIfChanged(w, Window.TitleProperty, w.Title, true);
                    break;
                case TextBox box when box.IsReadOnly:
                    SetIfChanged(box, TextBox.TextProperty, box.Text, true);
                    break;
            }
        }

        private static void TranslateTextBlock(TextBlock tb)
        {
            if (GetRaw(tb)) return;
            bool bound = BindingOperations.GetBindingExpressionBase(tb, TextBlock.TextProperty) != null;
            if (bound || tb.ReadLocalValue(TextBlock.TextProperty) != DependencyProperty.UnsetValue)
            {
                // نص مربوط ببيانات: ترجمة كاملة فقط، إلا إن كان محتوى زر/عنوان (ContentPresenter)
                bool fragments = !bound || tb.TemplatedParent is ContentPresenter;
                SetIfChanged(tb, TextBlock.TextProperty, tb.Text, fragments);
            }
            else
            {
                TranslateInlines(tb.Inlines);
            }
        }

        private static void TranslateInlines(InlineCollection inlines)
        {
            foreach (var inline in inlines.ToList())
            {
                if (inline is Run run && BindingOperations.GetBindingExpressionBase(run, Run.TextProperty) == null)
                {
                    var t = Translate(run.Text, true);
                    if (t != run.Text) run.Text = t;
                }
                else if (inline is Span span)
                    TranslateInlines(span.Inlines);
            }
        }

        private static void SetIfChanged(DependencyObject d, DependencyProperty dp, string? value, bool fragments)
        {
            if (string.IsNullOrEmpty(value)) return;
            var t = Translate(value, fragments);
            if (!string.Equals(t, value, StringComparison.Ordinal))
                d.SetCurrentValue(dp, t);
        }

        /// <summary>ترجمة مستند (كشف الحساب) وقلب اتجاهه. لا يفعل شيئاً في الوضع العربي.</summary>
        public static void Apply(FlowDocument doc)
        {
            if (!IsEnglish) return;
            ApplyTree(doc);
        }

        private static void ApplyTree(DependencyObject node)
        {
            if (node.ReadLocalValue(FrameworkElement.FlowDirectionProperty) is FlowDirection fd && fd == FlowDirection.RightToLeft)
                node.SetValue(FrameworkElement.FlowDirectionProperty, FlowDirection.LeftToRight);
            switch (node)
            {
                case Run run:
                    var t = Translate(run.Text, true);
                    if (t != run.Text) run.Text = t;
                    return;
                case TextBlock tb:
                    TranslateTextBlock(tb);
                    return;
            }
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().ToList())
                ApplyTree(child);
        }
    }
}
