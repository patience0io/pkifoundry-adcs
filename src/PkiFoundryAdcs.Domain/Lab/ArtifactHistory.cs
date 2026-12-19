using System.Security.Cryptography;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Keeps a file in the lab folder and remembers the copy it replaced. The current file stays at its name.
/// The earlier bytes move under history/, and the earlier row keeps the hash of those bytes.
/// </summary>
public static class ArtifactHistory
{
    public static void KeepBytes(LabProject project, string projectFilePath, string moduleId, string fileName, byte[] bytes, DateTimeOffset now)
    {
        var folder = ProjectArtifacts.Folder(project, projectFilePath, moduleId);
        if (folder is null)
            return;

        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, fileName);
        var relative = ProjectArtifacts.RelativeFolder(project, projectFilePath, moduleId) + "/" + fileName;
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var current = project.ScriptArtifacts.FirstOrDefault(item =>
            item.ModuleId == moduleId && item.RelativePath == relative && item.SupersededAt is null);
        if (current is not null && string.Equals(current.Sha256, hash, StringComparison.OrdinalIgnoreCase))
            return;

        if (File.Exists(destination))
        {
            var onDisk = Hashing.FileSha256(destination);
            if (!string.Equals(onDisk, hash, StringComparison.OrdinalIgnoreCase))
            {
                if (current is not null)
                    Archive(project, projectFilePath, current, now);
                else
                    MoveAside(destination, onDisk);
            }
        }

        File.WriteAllBytes(destination, bytes);
        project.ScriptArtifacts.Add(new ScriptArtifact
        {
            ModuleId = moduleId,
            RelativePath = relative,
            CopiedAt = now,
            Sha256 = hash
        });
        project.UpdatedAt = now;
    }

    /// <summary>Moves a kept script aside and marks its row replaced. The row's hash still matches the file it points at.</summary>
    public static void Archive(LabProject project, string projectFilePath, ScriptArtifact artifact, DateTimeOffset now)
    {
        var full = ProjectArtifacts.Resolve(projectFilePath, artifact.RelativePath);
        if (full is not null && File.Exists(full))
        {
            var kept = MoveAside(full, artifact.Sha256 ?? Hashing.FileSha256(full));
            if (kept is not null)
            {
                var slash = artifact.RelativePath.LastIndexOf('/');
                var folder = slash < 0 ? "" : artifact.RelativePath[..slash];
                artifact.RelativePath = folder + "/history/" + kept;
            }
        }

        artifact.SupersededAt = now;
    }

    /// <summary>Moves a file into a history folder beside it, named by its hash. Returns the history file's name.</summary>
    public static string? MoveAside(string fullPath, string hash)
    {
        var history = Path.Combine(Path.GetDirectoryName(fullPath)!, "history");
        Directory.CreateDirectory(history);
        var name = hash + "-" + Path.GetFileName(fullPath);
        var destination = Path.Combine(history, name);
        if (!File.Exists(destination))
            File.Move(fullPath, destination);
        else if (!string.Equals(Path.GetFullPath(fullPath), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            File.Delete(fullPath);
        return name;
    }
}
