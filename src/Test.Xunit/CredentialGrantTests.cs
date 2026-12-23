namespace Test.Xunit
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading.Tasks;

    using SharpAI.Database;
    using SharpAI.Database.Sqlite;
    using SharpAI.Security;

    using SyslogLogging;

    using Xunit;

    /// <summary>Full-access credential grants carry the owner's administrator rights; narrower grants do not.</summary>
    public sealed class CredentialGrantTests
    {
        /// <summary>Only a tenant-wide All/All grant counts as full access, and the legacy bootstrap grant is recognized exactly.</summary>
        [Fact]
        public void GrantClassification()
        {
            CredentialScopeAssignment full = CredentialGrants.CreateFullAccess("asn", "crd", "tenant");
            Assert.True(CredentialGrants.IsFullAccess(full));
            Assert.False(CredentialGrants.IsLegacyBootstrapGrant(full));
            Assert.False(CredentialGrants.IsFullAccess(null!));
            Assert.False(CredentialGrants.AnyFullAccess(null!));

            CredentialScopeAssignment scoped = CredentialGrants.CreateFullAccess("asn", "crd", "tenant");
            scoped.ResourceScope = ResourceScopeEnum.Resource;
            scoped.ResourceGuid = "model-1";
            Assert.False(CredentialGrants.IsFullAccess(scoped));

            CredentialScopeAssignment legacy = Grant(new List<string> { "Read", "Execute" }, new List<string> { ResourceTypes.Model, ResourceTypes.Inference });
            Assert.True(CredentialGrants.IsLegacyBootstrapGrant(legacy));
            Assert.False(CredentialGrants.IsFullAccess(legacy));

            CredentialScopeAssignment customized = Grant(new List<string> { "Read", "Execute", "Write" }, new List<string> { ResourceTypes.Model, ResourceTypes.Inference });
            Assert.False(CredentialGrants.IsLegacyBootstrapGrant(customized));
            Assert.False(CredentialGrants.IsFullAccess(Grant(new List<string> { "All" }, new List<string> { ResourceTypes.Inference })));
            Assert.False(CredentialGrants.IsFullAccess(Grant(new List<string> { "Read" }, new List<string> { ResourceTypes.All })));
            Assert.True(CredentialGrants.AnyFullAccess(new List<CredentialScopeAssignment> { legacy, full }));
        }

        /// <summary>A bearer token with a full-access grant from an administrator authenticates as an administrator.</summary>
        [Fact]
        public async Task FullAccessCredentialInheritsOwnerAdministrator()
        {
            string filename = Path.Combine(Path.GetTempPath(), "sharpai-grant-" + Guid.NewGuid().ToString("N") + ".db");
            using LoggingModule logging = new LoggingModule();
            logging.Settings.EnableConsole = false;
            try
            {
                using SqliteDatabaseDriver database = new SqliteDatabaseDriver(new DatabaseSettings { Filename = filename }, logging);
                await database.InitializeAsync();
                Tenant tenant = database.Tenants.Create(new Tenant { Name = "Grant tenant" });
                User admin = database.Users.Create(new User { TenantGuid = tenant.Guid, Email = "admin@example.test", IsAdmin = true });
                User member = database.Users.Create(new User { TenantGuid = tenant.Guid, Email = "member@example.test" });
                AuthenticationEngine engine = new AuthenticationEngine(database, new SessionTokenService("fixture signing key"));

                string adminFull = CreateToken(database, tenant, admin, CredentialGrants.CreateFullAccess("asn_admin_full", "crd_admin_full", tenant.Guid));
                RequestContext context = Resolve(engine, adminFull);
                Assert.True(context.IsAuthenticated);
                Assert.Equal(PrincipalTypeEnum.Credential, context.PrincipalType);
                Assert.True(context.IsAdmin);

                string adminLimited = CreateToken(database, tenant, admin, Grant(new List<string> { "Read", "Execute" },
                    new List<string> { ResourceTypes.Model, ResourceTypes.Inference }, "asn_admin_limited", "crd_admin_limited", tenant.Guid));
                Assert.False(Resolve(engine, adminLimited).IsAdmin);

                string memberFull = CreateToken(database, tenant, member, CredentialGrants.CreateFullAccess("asn_member_full", "crd_member_full", tenant.Guid));
                RequestContext memberContext = Resolve(engine, memberFull);
                Assert.True(memberContext.IsAuthenticated);
                Assert.False(memberContext.IsAdmin);
                Assert.False(memberContext.IsTenantAdmin);

                database.CredentialScopeAssignments.Delete("asn_admin_full");
                Assert.False(Resolve(engine, adminFull).IsAdmin);
            }
            finally { if (File.Exists(filename)) File.Delete(filename); }
        }

        private static string CreateToken(SqliteDatabaseDriver database, Tenant tenant, User owner, CredentialScopeAssignment grant)
        {
            string token = CredentialKeyGenerator.GenerateBearerToken();
            database.Credentials.Create(new Credential
            {
                Guid = grant.CredentialGuid, TenantGuid = tenant.Guid, UserGuid = owner.Guid, Name = grant.CredentialGuid,
                AccessKey = "bearer_" + PasswordHasher.Hash(token), SecretSha256 = PasswordHasher.Hash(token)
            });
            database.CredentialScopeAssignments.Create(grant);
            return token;
        }

        private static CredentialScopeAssignment Grant(List<string> permissions, List<string> resources,
            string assignmentGuid = "asn", string credentialGuid = "crd", string tenantGuid = "tenant")
        {
            return new CredentialScopeAssignment
            {
                Guid = assignmentGuid, CredentialGuid = credentialGuid, TenantGuid = tenantGuid,
                Permissions = permissions, ResourceTypes = resources
            };
        }

        private static RequestContext Resolve(AuthenticationEngine engine, string token)
        {
            return engine.Authenticate(true, "/v1/models", null, null, token, null, null);
        }
    }
}
