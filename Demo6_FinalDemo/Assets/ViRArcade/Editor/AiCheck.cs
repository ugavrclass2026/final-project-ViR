using System;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEngine;
using ViR.Mini;

namespace ViR.Editor
{
    /// <summary>
    /// Checks BOSS FORGE's AI path against the real VelChat server with the game's own code: four answer ideas,
    /// a whole boss sheet, and a 3D model download. CLI: Tools/arcade.sh ai (log in Logs/cli/ai.log).
    /// </summary>
    public static class AiCheck
    {
        public static void Run() => CliUtil.Run("AiCheck", () =>
        {
            if (!VelChat.Available) { CliUtil.Error("No VelChat host (Secrets/velchat.local.json)."); return false; }
            bool ok = true;
            Task.Run(async () =>
            {
                var t0 = DateTime.Now;
                var answers = new string[5];
                for (int q = 0; q < 5; q++)
                {
                    var opts = await BossBrain.AskOptions(q, answers, null);
                    CliUtil.Log($"Q{q + 1} ({(DateTime.Now - t0).TotalSeconds:0.0}s): {string.Join(" | ", opts)}");
                    answers[q] = opts[q % 4];
                    t0 = DateTime.Now;
                }
                var model = VelChat.MakeModel(BossBrain.ModelDescription(answers), 120f);
                var sheet = await BossBrain.AskSheet(answers);
                CliUtil.Log($"Sheet ({(DateTime.Now - t0).TotalSeconds:0.0}s): {JsonUtility.ToJson(sheet)}");
                string url = await model;
                using var http = new HttpClient();
                var bytes = await http.GetByteArrayAsync(url);
                bool glb = bytes.Length > 12 && bytes[0] == 'g' && bytes[1] == 'l' && bytes[2] == 'T' && bytes[3] == 'F';
                CliUtil.Log($"Model ({(DateTime.Now - t0).TotalSeconds:0.0}s): {bytes.Length / 1024} KB, GLB header {(glb ? "OK" : "MISSING")}");
                ok = glb;
            }).GetAwaiter().GetResult();
            // Offline fallbacks never fail
            var off = BossBrain.OfflineSheet(BossBrain.RandomAnswers(new System.Random(3)));
            CliUtil.Log("Offline sheet: " + JsonUtility.ToJson(off));
            return ok;
        });
    }
}
