// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

// The open handle owns the profile, not the presence of the file. Never delete
// the lock file: doing so can let different processes lock different file objects.
internal sealed class ProfileInstanceLease : IDisposable
{
    private readonly FileStream _handle;

    private ProfileInstanceLease(FileStream handle) => _handle = handle;

    public static bool TryAcquire(string profileDirectory, out ProfileInstanceLease? lease)
    {
        lease = null;
        string directory = Path.GetFullPath(profileDirectory);
        Directory.CreateDirectory(directory);
        try
        {
            var handle = new FileStream(Path.Combine(directory, ".afterline-instance.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            lease = new ProfileInstanceLease(handle);
            return true;
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
        {
            // Sharing/lock violations mean a cooperating process owns the
            // profile. Other I/O failures must reach the startup error path.
            return false;
        }
    }

    public void Dispose() => _handle.Dispose();
}
