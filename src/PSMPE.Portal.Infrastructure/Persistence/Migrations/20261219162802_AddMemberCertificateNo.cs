using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PSMPE.Portal.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMemberCertificateNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CertificateNo",
                table: "Members",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            // Case-insensitive uniqueness, same approach as MembershipNoCaseInsensitiveUnique: EF cannot
            // express a functional index, so it is raw SQL and deliberately absent from MemberConfiguration.
            // NULLs are distinct under a unique index in Postgres, so members without a number (every
            // migrated member at first) do not collide with each other.
            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX "IX_Members_CertificateNo_Lower"
                ON "Members" (lower("CertificateNo"));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_Members_CertificateNo_Lower\";");

            migrationBuilder.DropColumn(
                name: "CertificateNo",
                table: "Members");
        }
    }
}
