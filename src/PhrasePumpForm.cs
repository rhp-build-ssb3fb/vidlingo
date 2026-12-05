using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace VidLingo
{
    public class PumpCard
    {
        public string Word = "";
        public string Sentence = "";
        public string Ar = "";
        public string State = "";
    }

    /// <summary>A sentence-by-sentence listening review, after Language Reactor's PhrasePump.</summary>
    public class PhrasePumpForm : Window
    {
        readonly List<PumpCard> _cards;
        readonly Func<string, string> _stateOf;
        readonly Action<string, string> _setState;

        readonly TextBlock _progress = new TextBlock();
        readonly TextBlock _sentence = new TextBlock();
        readonly TextBlock _ar = new TextBlock();
        readonly TextBlock _word = new TextBlock();
        readonly TextBlock _hint = new TextBlock();
        readonly StackPanel _actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        int _i;
        int _done;

        static Brush B(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

        public PhrasePumpForm(List<PumpCard> cards, Func<string, string> stateOf, Action<string, string> setState)
        {
            _cards = cards ?? new List<PumpCard>();
            _stateOf = stateOf;
            _setState = setState;

            Title = "PhrasePump - review with sentences";
            Width = 720; Height = 520; MinWidth = 520; MinHeight = 380;
            Background = B("#14161F");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI, Tahoma");

            var root = new Grid { Margin = new Thickness(22) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _progress.Foreground = B("#9EA3C8"); _progress.FontSize = 13; _progress.VerticalAlignment = VerticalAlignment.Center;
            var title = new TextBlock { Text = "PhrasePump", Foreground = B("#FFFFFF"), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 14, 0) };
            head.Children.Add(title); head.Children.Add(_progress);
            root.Children.Add(head);

            var card = new Border { Background = B("#262A3E"), CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 14, 0, 14), Padding = new Thickness(26, 22, 26, 22) };
            var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _word.Foreground = B("#B388FF"); _word.FontSize = 26; _word.FontWeight = FontWeights.SemiBold; _word.HorizontalAlignment = HorizontalAlignment.Center; _word.Margin = new Thickness(0, 0, 0, 10);
            _sentence.Foreground = B("#FFFFFF"); _sentence.FontSize = 24; _sentence.TextWrapping = TextWrapping.Wrap; _sentence.TextAlignment = TextAlignment.Center;
            _ar.Foreground = B("#C9B96A"); _ar.FontSize = 18; _ar.TextWrapping = TextWrapping.Wrap; _ar.TextAlignment = TextAlignment.Center; _ar.FlowDirection = FlowDirection.RightToLeft; _ar.Margin = new Thickness(0, 10, 0, 0);
            _hint.Foreground = B("#8E93B5"); _hint.FontSize = 13; _hint.TextWrapping = TextWrapping.Wrap; _hint.TextAlignment = TextAlignment.Center; _hint.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(_word); body.Children.Add(_sentence); body.Children.Add(_ar); body.Children.Add(_hint);
            card.Child = body;
            Grid.SetRow(card, 1);
            root.Children.Add(card);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(Button("✓  Known", "#2E7D32", () => Grade(WordState.Known)));
            buttons.Children.Add(Button("📖  Learn", "#6C63F2", () => Grade(WordState.Marked)));
            buttons.Children.Add(Button("⊘  Don't learn", "#4A4F6A", () => Grade(WordState.DontLearn)));
            var close = Button("Close", "#2E3350", Close);
            buttons.Children.Add(close);
            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);

            Content = root;
            KeyDown += (s, a) =>
            {
                if (a.Key == Key.Escape) Close();
                else if (a.Key == Key.D1 || a.Key == Key.NumPad1) Grade(WordState.Known);
                else if (a.Key == Key.D2 || a.Key == Key.NumPad2) Grade(WordState.Marked);
                else if (a.Key == Key.D3 || a.Key == Key.NumPad3) Grade(WordState.DontLearn);
                else if (a.Key == Key.Right) Show(_i + 1);
            };
            Loaded += (s, a) => Show(0);
        }

        Button Button(string text, string bg, Action click)
        {
            var b = new Button
            {
                Content = text, Margin = new Thickness(5, 0, 5, 0), Padding = new Thickness(16, 8, 16, 8), FontSize = 15,
                Background = B(bg), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand
            };
            b.Click += (s, a) => click();
            return b;
        }

        void Show(int index)
        {
            if (_cards.Count == 0)
            {
                _progress.Text = "";
                _word.Text = "";
                _sentence.Text = "No sentences yet. Save a few words while watching, then come back.";
                _ar.Text = "";
                _hint.Text = "PhrasePump picks sentences that contain words you saved or marked to learn.";
                return;
            }
            if (index >= _cards.Count)
            {
                _progress.Text = _done + " / " + _cards.Count + " reviewed";
                _word.Text = "";
                _sentence.Text = "That is the end of this round. Well done.";
                _ar.Text = "";
                _hint.Text = "Press Close, then open PhrasePump again for another round.";
                return;
            }
            if (index < 0) index = 0;
            _i = index;
            var c = _cards[_i];
            _progress.Text = (_i + 1) + " / " + _cards.Count;
            _word.Text = c.Word;
            _sentence.Inlines.Clear();
            var rx = new System.Text.RegularExpressions.Regex(@"\b" + System.Text.RegularExpressions.Regex.Escape(c.Word) + @"\w{0,3}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            int pos = 0;
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(c.Sentence ?? ""))
            {
                if (m.Index > pos) _sentence.Inlines.Add(new Run((c.Sentence ?? "").Substring(pos, m.Index - pos)));
                _sentence.Inlines.Add(new Run(m.Value) { Foreground = B("#B388FF"), FontWeight = FontWeights.Bold });
                pos = m.Index + m.Length;
            }
            if (pos < (c.Sentence ?? "").Length) _sentence.Inlines.Add(new Run((c.Sentence ?? "").Substring(pos)));
            _ar.Text = c.Ar ?? "";
            string st = _stateOf(c.Word);
            _hint.Text = string.IsNullOrEmpty(st) ? "New word. What do you want to do with it?" : "Now marked: " + WordState.Label(st);
        }

        void Grade(string state)
        {
            if (_cards.Count == 0 || _i >= _cards.Count) return;
            var c = _cards[_i];
            _setState(c.Word, state);
            _done++;
            Show(_i + 1);
        }
    }
}
