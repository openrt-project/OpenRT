using System;
using System.IO;
using OpenRT.Rating;

namespace OpenRT.Storage
{
    /// <summary>
    /// Reads Rhythm Rating model files from disk and parses them with <see cref="RhythmRatingModel"/>.
    /// Keeps filesystem access in the library layer while <see cref="RhythmRatingModel"/> stays pure.
    /// </summary>
    public static class RhythmRatingModelFiles
    {
        /// <summary>Where the game ships the model: next to the executable.</summary>
        public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Resources", "Rating", "rr-model.json");

        /// <summary>Reads the shipped model from <see cref="DefaultPath"/>. Throws <see cref="RatingException"/> when missing or malformed.</summary>
        public static RhythmRatingModel LoadDefault() => Load(DefaultPath);

        /// <summary>Reads a model file at <paramref name="path"/>. Throws <see cref="RatingException"/> when missing or malformed.</summary>
        public static RhythmRatingModel Load(string path)
        {
            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new RatingException(RatingException.ModelMissing, $"no model at {path}", ex);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new RatingException(RatingException.ModelInvalid, $"cannot read {path}: {ex.Message}", ex);
            }
            return RhythmRatingModel.Parse(json);
        }
    }
}
