using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nightmap
{
    //enums for prev class and telescope profile data structure


    public enum StarHopConvenience
    {
        Strong,
        Average,
        Weak,
        VeryWeak,
        NotConsidered
    }

    public enum OpticalDesign
    {
        Refractor,
        ReflectorNewtonian,
        SchmidtCassegrain,
        MaksutovCassegrain,
        Other
    }

    public class TelescopeProfile
    {
        //has to be unique, caps don't count
        public string Name = "";

        public double ApertureMm;
        public double FocalLengthMm;
        public OpticalDesign Design = OpticalDesign.Other;

        public double WidestEyepieceMm = 24.0;
        public double WidestEyepieceApparentFovDeg = 68.0;

        public StarHopConvenience HopConvenience = StarHopConvenience.Average;

        public TelescopeProfile Clone() => (TelescopeProfile)MemberwiseClone();

        public double FocalRatio => ApertureMm > 0 ? FocalLengthMm / ApertureMm : 0;

        public double WidestTrueFovDeg
        {
            get
            {
                if (FocalLengthMm <= 0) return WidestEyepieceApparentFovDeg;

                double magnification = FocalLengthMm / WidestEyepieceMm;
                return WidestEyepieceApparentFovDeg / magnification;
            }
        }
    }

    //remembers your telescopes so you don't have to retype them every single launch

    public class TelescopeProfileStore
    {
        private const string FileName = "nightmap_telescopes.json";

        private class StoreFile
        {
            public string ActiveName { get; set; }
            public List<TelescopeProfile> Profiles { get; set; } = new List<TelescopeProfile>();
        }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            IncludeFields = true, // TelescopeProfile uses public fields
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly string _path;
        private StoreFile _data;

        public TelescopeProfileStore(string documentsOverridePath = null)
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

        public string FilePath => _path;

        //Read

        public IReadOnlyList<TelescopeProfile> All => _data.Profiles;

        public TelescopeProfile Active =>
            _data.ActiveName == null ? null : Find(_data.ActiveName);

        //takes a name or its number in the list (counting from 1)
        public TelescopeProfile Find(string nameOrIndex)
        {
            if (string.IsNullOrWhiteSpace(nameOrIndex)) return null;
            string key = nameOrIndex.Trim();

            var byName = _data.Profiles.FirstOrDefault(p =>
                string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
            if (byName != null) return byName;

            if (int.TryParse(key, out int index) && index >= 1 && index <= _data.Profiles.Count)
                return _data.Profiles[index - 1];

            return null;
        }

        public bool NameExists(string name) =>
            _data.Profiles.Any(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

        //Create

        public bool Add(TelescopeProfile profile, out string error)
        {
            error = null;
            if (!ValidateName(profile?.Name, out error)) return false;

            if (NameExists(profile.Name))
            {
                error = $"A telescope named '{profile.Name}' already exists. Use: telescope edit {profile.Name}";
                return false;
            }

            profile.Name = profile.Name.Trim();
            _data.Profiles.Add(profile);
            Save();
            return true;
        }

        //Update

        //renaming is fine as long as the name isn't taken
        public bool Update(string existingName, TelescopeProfile updated, out string error)
        {
            error = null;
            var current = Find(existingName);
            if (current == null)
            {
                error = $"No telescope called '{existingName}'.";
                return false;
            }

            if (!ValidateName(updated?.Name, out error)) return false;

            bool renamed = !string.Equals(current.Name, updated.Name.Trim(), StringComparison.OrdinalIgnoreCase);
            if (renamed && NameExists(updated.Name))
            {
                error = $"A telescope named '{updated.Name}' already exists.";
                return false;
            }

            bool wasActive = string.Equals(_data.ActiveName, current.Name, StringComparison.OrdinalIgnoreCase);

            updated.Name = updated.Name.Trim();
            int i = _data.Profiles.IndexOf(current);
            _data.Profiles[i] = updated;
            if (wasActive) _data.ActiveName = updated.Name;

            Save();
            return true;
        }

        public bool SetActive(string nameOrIndex)
        {
            var p = Find(nameOrIndex);
            if (p == null) return false;
            _data.ActiveName = p.Name;
            Save();
            return true;
        }

        //Delete

        public bool Delete(string nameOrIndex, out string deletedName)
        {
            deletedName = null;
            var p = Find(nameOrIndex);
            if (p == null) return false;

            deletedName = p.Name;
            _data.Profiles.Remove(p);

            if (string.Equals(_data.ActiveName, p.Name, StringComparison.OrdinalIgnoreCase))
                _data.ActiveName = _data.Profiles.FirstOrDefault()?.Name;

            Save();
            return true;
        }

        //persistence

        private static bool ValidateName(string name, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(name))
            {
                error = "A telescope needs a name.";
                return false;
            }
            if (name.Trim().Length > 40)
            {
                error = "Keep the name under 40 characters.";
                return false;
            }
            return true;
        }

        private void Load()
        {
            try
            {
                if (File.Exists(_path))
                {
                    string json = File.ReadAllText(_path);
                    _data = JsonSerializer.Deserialize<StoreFile>(json, JsonOptions);
                }
                _data ??= new StoreFile();
            }
            catch
            {
                //file's busted, start fresh
                _data = new StoreFile();
            }

            _data.Profiles ??= new List<TelescopeProfile>();
        }

        private void Save()
        {
            try
            {
                File.WriteAllText(_path, JsonSerializer.Serialize(_data, JsonOptions));
            }
            catch
            {
                //didn't save, oh well, not worth crashing over
            }
        }
    }
}
