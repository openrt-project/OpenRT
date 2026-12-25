using System;
using OpenRT.Localization;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>
    /// The numbers of the play HUD that stand among words: the line of six judgments, the combo and the accuracy. They change
    /// with a judged note, so the words around the numbers are built once for the words in use, and a judged note builds only
    /// the strings it shows. Use it from one thread.
    /// </summary>
    internal sealed class CountLine
    {
        // Stands where a number goes while the words around it are built. No text holds a control character.
        private const string Mark = "\u0001";

        private TextSet? from;
        private Words marvelousWords, perfectWords, greatWords, goodWords, badWords, missWords, comboWords, accuracyWords;

        public string Of(int marvelous, int perfect, int great, int good, int bad, int miss)
        {
            BuildWords();
            return $"{marvelousWords.Before}{marvelous}{marvelousWords.After}   {perfectWords.Before}{perfect}{perfectWords.After}   " +
                $"{greatWords.Before}{great}{greatWords.After}   {goodWords.Before}{good}{goodWords.After}   " +
                $"{badWords.Before}{bad}{badWords.After}   {missWords.Before}{miss}{missWords.After}";
        }

        /// <summary>The six judgments of <see cref="Of"/>, each as a text of its own.</summary>
        public void Each(string[] into, int marvelous, int perfect, int great, int good, int bad, int miss)
        {
            BuildWords();
            into[0] = $"{marvelousWords.Before}{marvelous}{marvelousWords.After}";
            into[1] = $"{perfectWords.Before}{perfect}{perfectWords.After}";
            into[2] = $"{greatWords.Before}{great}{greatWords.After}";
            into[3] = $"{goodWords.Before}{good}{goodWords.After}";
            into[4] = $"{badWords.Before}{bad}{badWords.After}";
            into[5] = $"{missWords.Before}{miss}{missWords.After}";
        }

        public string Combo(int combo)
        {
            BuildWords();
            return $"{comboWords.Before}{combo}{comboWords.After}";
        }

        /// <summary>The accuracy with two decimals, as a share of a hundred.</summary>
        public string Accuracy(double accuracy)
        {
            BuildWords();
            return $"{accuracyWords.Before}{accuracy:F2}{accuracyWords.After}";
        }

        private void BuildWords()
        {
            var current = TextStore.Current;
            if (ReferenceEquals(current, from)) return;
            marvelousWords = Words.Around(Texts.Play.FirstTierCount(Mark));
            perfectWords = Words.Around(Texts.Play.SecondTierCount(Mark));
            greatWords = Words.Around(Texts.Play.ThirdTierCount(Mark));
            goodWords = Words.Around(Texts.Play.FourthTierCount(Mark));
            badWords = Words.Around(Texts.Play.FifthTierCount(Mark));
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
