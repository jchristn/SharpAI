namespace SharpAI.Server.Classes.Runtime
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    using SharpAI.Database;
    using SharpAI.Security;

    /// <summary>
    /// Provisions a revocable administrator bearer credential once per administrator account: it holds a
    /// full-access grant, so it acts with the administrator's rights.
    /// Plaintext is kept outside the database in an owner-readable bootstrap file. Not thread safe;
    /// invoke once during startup before accepting requests.
    /// </summary>
    public static class BootstrapCredential
    {
        /// <summary>
        /// Create the initial API credential and its grant, recovering safely after interrupted startup.
        /// An existing provisioning marker prevents deleted or revoked credentials from being recreated.
        /// </summary>
        /// <param name="database">Initialized account database.</param>
        /// <param name="admin">Default administrator who owns the credential.</param>
        public static void Ensure(DatabaseDriverBase database, User admin)
        {
            ArgumentNullException.ThrowIfNull(database);
            ArgumentNullException.ThrowIfNull(admin);
            string directory = Environment.GetEnvironmentVariable("SHARPAI_AUTH_DIRECTORY") ?? "./auth";
            Directory.CreateDirectory(directory);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            string tokenFile = Path.Combine(directory, "default-bearer-token");
            string markerFile = Path.Combine(directory, "default-credential-owner");
            Credential existing = database.Credentials.Read("crd_bootstrap_" + admin.Guid);
            if (existing != null && File.Exists(tokenFile))
            {
                string bootstrapToken = File.ReadAllText(tokenFile).Trim();
                if (PasswordHasher.Verify(bootstrapToken, existing.SecretSha256))
                {
                    CredentialTokenVault.Reveal(existing);
                    CredentialTokenVault.Store(existing, bootstrapToken);
                }
            }
            UpgradeLegacyGrant(database, admin);
            if (File.Exists(markerFile) && File.ReadAllText(markerFile).Trim() == admin.Guid) return;
            string credentialId = "crd_bootstrap_" + admin.Guid;
            Credential credential = database.Credentials.Read(credentialId);
            if (credential == null)
            {
                string bearer = File.Exists(tokenFile) && !File.Exists(markerFile)
                    ? File.ReadAllText(tokenFile).Trim() : CredentialKeyGenerator.GenerateBearerToken();
                if (!bearer.StartsWith("sharpai_", StringComparison.Ordinal) || bearer.Length != 72)
                    throw new InvalidOperationException("Invalid bootstrap token file.");
                WritePrivate(tokenFile, bearer);
                credential = database.Credentials.Create(new Credential
                {
                    Guid = credentialId,
                    TenantGuid = admin.TenantGuid,
                    UserGuid = admin.Guid,
                    Name = "Default API bearer token",
                    AccessKey = "bearer_" + PasswordHasher.Hash(bearer),
                    SecretSha256 = PasswordHasher.Hash(bearer)
                });
            }
            string assignmentId = "asn_bootstrap_" + admin.Guid;
            if (database.CredentialScopeAssignments.GetForCredential(admin.TenantGuid, credentialId).Count == 0)
                database.CredentialScopeAssignments.Create(CredentialGrants.CreateFullAccess(assignmentId, credentialId, admin.TenantGuid));
            if (File.Exists(tokenFile))
            {
                string bootstrapToken = File.ReadAllText(tokenFile).Trim();
                if (PasswordHasher.Verify(bootstrapToken, credential.SecretSha256)) CredentialTokenVault.Store(credential, bootstrapToken);
            }
            WritePrivate(markerFile, admin.Guid);
        }

        private static void UpgradeLegacyGrant(DatabaseDriverBase database, User admin)
        {
            // Releases before 4.1.0 gave the bootstrap token Read/Execute on Model and Inference. Upgrade that exact,
            // unmodified grant to full access; customized grants and deleted credentials are left alone.
            string credentialId = "crd_bootstrap_" + admin.Guid;
            string assignmentId = "asn_bootstrap_" + admin.Guid;
            Credential credential = database.Credentials.Read(credentialId);
            if (credential == null) return;
            List<CredentialScopeAssignment> assignments = database.CredentialScopeAssignments.GetForCredential(admin.TenantGuid, credentialId);
            if (assignments.Count != 1 || assignments[0].Guid != assignmentId || !CredentialGrants.IsLegacyBootstrapGrant(assignments[0])) return;
            database.CredentialScopeAssignments.Delete(assignmentId);
            database.CredentialScopeAssignments.Create(CredentialGrants.CreateFullAccess(assignmentId, credentialId, admin.TenantGuid));
        }

        private static void WritePrivate(string path, string value)
        {
            string temporary = path + ".tmp";
            FileStreamOptions options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (FileStream stream = new FileStream(temporary, options))
            using (StreamWriter writer = new StreamWriter(stream)) writer.Write(value);
            File.Move(temporary, path, true);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
