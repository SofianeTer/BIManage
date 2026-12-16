using System.Collections.Generic;
using System.IO;
using System.Linq;
using SofTerPro.Core;
using SofTerPro.Models;

namespace SofTerPro.Services
{
    /// <summary>Named setup profiles stored as XML in %AppData%\KCD\SheetOut\Profiles.</summary>
    public static class ProfileService
    {
        public static string Folder => Path.Combine(ExportSettings.AppFolder, "Profiles");

        public static string PathFor(string name) =>
            Path.Combine(Folder, NamingService.Sanitize(name, false, false) + ".xml");

        public static List<string> List()
        {
            if (!Directory.Exists(Folder)) return new List<string>();
            return Directory.GetFiles(Folder, "*.xml")
                .Select(Path.GetFileNameWithoutExtension)
                .OrderBy(n => n, NaturalComparer.Instance)
                .ToList();
        }

        public static bool Exists(string name) => File.Exists(PathFor(name));

        public static ExportSettings Load(string name) => ExportSettings.LoadFrom(PathFor(name));

        public static void Save(string name, ExportSettings settings)
        {
            // store a clean copy so the per-user "last profile" marker is not part of the profile
            var copy = new ExportSettings();
            copy.CopyFrom(settings);
            copy.SaveTo(PathFor(name));
        }

        public static void Delete(string name)
        {
            string p = PathFor(name);
            if (File.Exists(p)) File.Delete(p);
        }

        /// <summary>Validates and copies an exported profile file into the profiles folder. Returns its name.</summary>
        public static string Import(string file)
        {
            ExportSettings s = ExportSettings.LoadFrom(file); // throws if it is not a SofTer-Pro profile
            string name = Path.GetFileNameWithoutExtension(file);
            Save(name, s);
            return NamingService.Sanitize(name, false, false);
        }
    }
}
