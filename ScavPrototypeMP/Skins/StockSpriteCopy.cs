using System.IO;

// old packs keep the painted head in Body. a later export also dropped the vanilla head into Head.
// that vanilla file must not cover the painted one.
internal static class StockSpriteCopy {
    internal static bool IsDefaultCopy(string file) {
        if (string.IsNullOrEmpty(file) || !File.Exists(file))
            return false;
        string species = SpeciesRoot(file);
        if (species == null)
            return false;
        string name = Path.GetFileName(file);
        return Same(file, Path.Combine(species, "default", "Head", name))
            || Same(file, Path.Combine(species, "default", "Hands", name))
            || Same(file, Path.Combine(species, "default", "Body", name));
    }

    internal static bool LosesToBody(string headFile, string slotRoot) {
        if (string.IsNullOrEmpty(slotRoot) || !IsDefaultCopy(headFile))
            return false;
        string bodyFile = Path.Combine(slotRoot, "Body", Path.GetFileName(headFile));
        return File.Exists(bodyFile) && !IsDefaultCopy(bodyFile);
    }

    static string SpeciesRoot(string file) {
        DirectoryInfo folder = new DirectoryInfo(Path.GetDirectoryName(file) ?? "");
        DirectoryInfo slot = folder.Parent;
        DirectoryInfo species = slot != null ? slot.Parent : null;
        return species != null ? species.FullName : null;
    }

    static bool Same(string file, string other) {
        if (!File.Exists(other))
            return false;
        var leftInfo = new FileInfo(file);
        var rightInfo = new FileInfo(other);
        if (leftInfo.Length != rightInfo.Length)
            return false;
        byte[] left = File.ReadAllBytes(file);
        byte[] right = File.ReadAllBytes(other);
        if (left.Length != right.Length)
            return false;
        for (int i = 0; i < left.Length; i++) {
            if (left[i] != right[i])
                return false;
        }
        return true;
    }
}
