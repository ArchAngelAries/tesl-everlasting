using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-138: every file path a mod's own files name (images, audio, boards, models, music, stories...) is joined to the
    // mod's folder and must stay inside it. Containment is exact: the full path lies under the mod folder plus a separator,
    // so "../", an absolute path, a drive letter or a sibling folder whose name starts the same ("mod-x" next to "mod")
    // never passes. An outside path is refused with one problem line naming the mod and the field (logged once as
    // "OFFLINE MODS problem", and listed in the mod report); the rest of the mod still loads.
    public static class OfflineModPaths
    {
        public static bool Inside(string dir, string file)
        {
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(file)) return false;
            try
            {
                string root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return Path.GetFullPath(file).StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }   // illegal characters, a malformed or too long path
        }

        // The mod folder of a loader's own subfolder (<mod>/boards, <mod>/avatars, ...).
        public static string RootOf(string subfolder) { return Path.GetDirectoryName(subfolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)); }

        // rel joined to baseDir (a folder of the mod): the full path, or null when it is not inside modRoot.
        public static string Join(string modRoot, string baseDir, string rel)
        {
            if (string.IsNullOrEmpty(rel)) return null;
            string full;
            try { full = Path.GetFullPath(Path.Combine(baseDir, rel)); }
            catch (Exception) { return null; }
            return Inside(modRoot, full) ? full : null;
        }

        // Join, and on a refusal one problem line "<mod>: <field> path is outside the mod folder, refused: <rel>".
        public static string Join(string modRoot, string baseDir, string rel, string modId, string field, List<string> problems)
        {
            if (string.IsNullOrEmpty(rel)) return null;
            string full = Join(modRoot, baseDir, rel);
            if (full == null) Refuse(modId + ": " + field, rel, problems);
            return full;
        }

        public static string Refusal(string what, string rel) { return what + " path is outside the mod folder, refused: " + rel; }

        public static void Refuse(string what, string rel, List<string> problems)
        {
            string line = Refusal(what, rel);
            if (problems == null) Debug.LogWarning("OFFLINE MODS problem: " + line);
            else if (!problems.Contains(line)) problems.Add(line);
        }
    }
}
