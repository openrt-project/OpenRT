using System;
using OpenRT.Localization;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>
    /// The numbers of the play HUD that stand among words: the line of six judgments, the combo and the accuracy. They change
    /// with a judged note, so the words around the numbers are built once for the words in use, and each text is written into
    /// one buffer, which the next call writes over: a judged note builds no string. Use it from one thread.
    /// </summary>
    internal sealed class CountLine
    {
        // Stands where a number goes while the words around it are built. No text holds a control character.
        private const string Mark = "\u0001";

        private TextSet? from;
        private Words marvelousWords, perfectWords, greatWords, goodWords, badWords, okWords, missWords, comboWords, accuracyWords;
        private char[] buffer = new char[128];

        public ReadOnlySpan<char> Of(int marvelous, int perfect, int great, int good, int bad, int miss)
        {
            BuildWords();
            int written;
            while (!buffer.AsSpan().TryWrite(
                $"{marvelousWords.Before}{marvelous}{marvelousWords.After}   {perfectWords.Before}{perfect}{perfectWords.After}   {greatWords.Before}{great}{greatWords.After}   {goodWords.Before}{good}{goodWords.After}   {badWords.Before}{bad}{badWords.After}   {missWords.Before}{miss}{missWords.After}",
                out written))
            {
                Grow();
            }
            return buffer.AsSpan(0, written);
        }

        /// <summary>The four Official Rhythm Typer judgment counts (Perfect, Good, OK, Miss), omitting Marvelous.</summary>
        public ReadOnlySpan<char> OfOfficial(int perfect, int good, int ok, int miss)
        {
            BuildWords();
            int written;
            while (!buffer.AsSpan().TryWrite(
                $"{perfectWords.Before}{perfect}{perfectWords.After}   {goodWords.Before}{good}{goodWords.After}   {okWords.Before}{ok}{okWords.After}   {missWords.Before}{miss}{missWords.After}",
                out written))
            {
                Grow();
            }
            return buffer.AsSpan(0, written);
        }

        /// <summary>One of the four Official RT judgments of <see cref="OfOfficial"/> as a text of its own, 0 for Perfect.</summary>
        public ReadOnlySpan<char> OfficialItem(int tier, int count)
        {
            BuildWords();
            var words = tier switch
            {
                0 => perfectWords,
                1 => goodWords,
                2 => okWords,
                _ => missWords
            };
            return Around(words, count);
        }

        /// <summary>One of the six judgments of <see cref="Of"/> as a text of its own, 0 for the first.</summary>
        public ReadOnlySpan<char> Item(int tier, int count)
        {
            BuildWords();
            var words = tier switch
            {
                0 => marvelousWords,
                1 => perfectWords,
                2 => greatWords,
                3 => goodWords,
                4 => badWords,
                _ => missWords
            };
            return Around(words, count);
        }

        public ReadOnlySpan<char> Combo(int combo)
        {
            BuildWords();
            return Around(comboWords, combo);
        }

        /// <summary>The accuracy with two decimals, as a share of a hundred.</summary>
        public ReadOnlySpan<char> Accuracy(double accuracy)
        {
            BuildWords();
            int written;
            while (!buffer.AsSpan().TryWrite($"{accuracyWords.Before}{accuracy:F2}{accuracyWords.After}", out written))
            {
                Grow();
            }
            return buffer.AsSpan(0, written);
        }

        private ReadOnlySpan<char> Around(Words words, int number)
        {
            int written;
            while (!buffer.AsSpan().TryWrite($"{words.Before}{number}{words.After}", out written))
            {
                Grow();
            }
            return buffer.AsSpan(0, written);
        }

        // The words come from files, so no length is known ahead.
        private void Grow() => buffer = new char[buffer.Length * 2];

        private void BuildWords()
        {
            var current = TextStore.Current;
            if (ReferenceEquals(current, from)) return;
            marvelousWords = Words.Around(Texts.Play.FirstTierCount(Mark));
            perfectWords = Words.Around(Texts.Play.SecondTierCount(Mark));
            greatWords = Words.Around(Texts.Play.ThirdTierCount(Mark));
            goodWords = Words.Around(Texts.Play.FourthTierCount(Mark));
            badWords = Words.Around(Texts.Play.FifthTierCount(Mark));
            okWords = Words.Around(Texts.Play.OfficialOkCount(Mark));
            missWords = Words.Around(Texts.Play.SixthTierCount(Mark));
            comboWords = Words.Around(Texts.Play.ComboCounter(Mark));
            accuracyWords = Words.Around(Texts.Common.PercentValue(Mark));
            from = current;
        }

        // What a text says before and after its number.
        private readonly record struct Words(string Before, string After)
        {
            public static Words Around(string text)
            {
                int at = text.IndexOf(Mark, StringComparison.Ordinal);
                return at < 0 ? new Words(text, "") : new Words(text[..at], text[(at + Mark.Length)..]);
            }
        }
    }
}
