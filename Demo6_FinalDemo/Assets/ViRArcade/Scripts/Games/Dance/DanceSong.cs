using System;
using System.Collections.Generic;
using UnityEngine;

namespace ViR.Dance
{
    public enum Lane { Left = 0, Down = 1, Up = 2, Right = 3 }

    /// <summary>One difficulty's arrows: times (s from the start of the song) and lanes, sorted by time.</summary>
    [Serializable]
    public class DanceChart
    {
        public float[] t = new float[0];
        public int[] l = new int[0];
        public int Count => Mathf.Min(t.Length, l.Length);
    }

    /// <summary>
    /// A song for DANCE REVOLUTION: Resources/Dance/&lt;id&gt;.wav + &lt;id&gt;.json, both written by
    /// Tools/dance_music/make_songs.py (the charts come from the same notes as the music).
    /// </summary>
    [Serializable]
    public class DanceSong
    {
        public string id, title, artist, color;
        public float bpm, length, preview;
        public int stars;
        public DanceChart easy, normal, hard;

        [NonSerialized] public AudioClip clip;

        public static readonly string[] LevelNames = { "EASY", "NORMAL", "HARD" };

        public DanceChart Chart(int level) => level <= 0 ? easy : level == 1 ? normal : hard;

        public Color Accent => color switch
        {
            "cyan" => Palette.Cyan,
            "lemon" => Palette.Lemon,
            "mint" => Palette.Mint,
            _ => Palette.Pink,
        };

        /// <summary>Difficulty number shown on the song select (1 easiest .. 5).</summary>
        public int Rating(int level) => Mathf.Clamp(stars + level, 1, 5);

        static string BestKey(string id, int level) => $"ViR.Dance.{id}.{level}";
        public int Best(int level) => PlayerPrefs.GetInt(BestKey(id, level), 0);
        public string BestGrade(int level) => PlayerPrefs.GetString(BestKey(id, level) + ".grade", "");
        public bool SaveBest(int level, int score, string grade)
        {
            if (score <= Best(level)) return false;
            PlayerPrefs.SetInt(BestKey(id, level), score);
            PlayerPrefs.SetString(BestKey(id, level) + ".grade", grade);
            PlayerPrefs.Save();
            return true;
        }

        /// <summary>Every song in Resources/Dance, easiest first.</summary>
        public static List<DanceSong> LoadAll()
        {
            var list = new List<DanceSong>();
            foreach (var ta in Resources.LoadAll<TextAsset>("Dance"))
            {
                try
                {
                    var s = JsonUtility.FromJson<DanceSong>(ta.text);
                    if (s == null || string.IsNullOrEmpty(s.id)) continue;
                    s.clip = Resources.Load<AudioClip>("Dance/" + s.id);
                    if (s.clip == null) { Debug.LogWarning("ViR: no audio for dance song " + s.id); continue; }
                    list.Add(s);
                }
                catch (Exception e) { Debug.LogWarning("ViR: bad dance song " + ta.name + ": " + e.Message); }
            }
            list.Sort((a, b) => a.stars != b.stars ? a.stars.CompareTo(b.stars) : a.bpm.CompareTo(b.bpm));
            return list;
        }
    }

    /// <summary>Timing judgements (seconds either side of the beat) and scoring, kept pure for tests.</summary>
    public static class DanceRules
    {
        public const float Perfect = 0.07f, Great = 0.13f, Good = 0.2f;
        public enum Judgement { None = -1, Perfect = 0, Great = 1, Good = 2, Miss = 3 }

        public static Judgement Judge(float error)
        {
            float e = Mathf.Abs(error);
            return e <= Perfect ? Judgement.Perfect : e <= Great ? Judgement.Great : e <= Good ? Judgement.Good : Judgement.None;
        }

        /// <summary>Points for one arrow; a perfect run of the whole chart scores 1,000,000.</summary>
        public static float Points(Judgement j, int notes) => j switch
        {
            Judgement.Perfect => 1_000_000f / Mathf.Max(1, notes),
            Judgement.Great => 600_000f / Mathf.Max(1, notes),
            Judgement.Good => 250_000f / Mathf.Max(1, notes),
            _ => 0f,
        };

        public static string Grade(int score) =>
            score >= 950_000 ? "S" : score >= 880_000 ? "A" : score >= 750_000 ? "B" : score >= 600_000 ? "C" : "D";
    }
}
