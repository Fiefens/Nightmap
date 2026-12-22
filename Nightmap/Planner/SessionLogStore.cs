using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Nightmap
{
    public class SessionLogEntry
    {
        public string TargetId { get; set; }
        public DateTime ShownUtc { get; set; }
        public double Score { get; set; }
    }


    public class SessionLogStore
    {
        private const string FileName = "nightmap_session_log.json";

        private const double DecayHalfLifeDays = 7.0;
        private const double MaxPenalty = 0.6; // repeats can still show up, just less

        private readonly string _path;
        private List<SessionLogEntry> _entries;

        public SessionLogStore(string documentsOverridePath = null)
        {
            string documents = documentsOverridePath
                ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string dir = Path.Combine(documents, "Nightmap");

            try
            {
                Directory.CreateDirectory(dir);
            }
            catch
            {
                //can't write to Documents? temp folder it is
                dir = Path.Combine(Path.GetTempPath(), "Nightmap");
                Directory.CreateDirectory(dir);
            }

            _path = Path.Combine(dir, FileName);
            Load();
        }

        private void Load()
        {
            try
            {
                if (File.Exists(_path))
                {
                    string json = File.ReadAllText(_path);
                    _entries = JsonSerializer.Deserialize<List<SessionLogEntry>>(json);
                }
                _entries ??= new List<SessionLogEntry>();
            }
            catch
            {
                _entries = new List<SessionLogEntry>();
            }
        }

        public double NoveltyPenalty(string targetId, DateTime asOfUtc)
        {
            var last = _entries
                .Where(e => e.TargetId == targetId)
                .OrderByDescending(e => e.ShownUtc)
                .FirstOrDefault();

            if (last == null) return 0;

            double daysSince = Math.Max(0, (asOfUtc - last.ShownUtc).TotalDays);
            double decay = Math.Pow(0.5, daysSince / DecayHalfLifeDays);
            return MaxPenalty * decay;
        }

        public void RecordShown(IEnumerable<(string TargetId, double Score)> targets, DateTime shownUtc)
        {
            foreach (var (id, score) in targets)
                _entries.Add(new SessionLogEntry { TargetId = id, ShownUtc = shownUtc, Score = score });

            Save();
        }

        private void Save()
        {
            try
            {
                var json = JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_path, json);
            }
            catch
            {

            }
        }
    }
}
