using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PersonalPortfolioTracker.Migrations
{
    public partial class RequireGoogleAuthenticator : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>("GoogleSubject", "Investors", type: "varchar(255)", unicode: false, maxLength: 255, nullable: true);
            migrationBuilder.AddColumn<byte[]>("MfaSecret", "Investors", type: "varbinary(max)", nullable: true);
            migrationBuilder.AddColumn<long>("MfaLastStep", "Investors", type: "bigint", nullable: true);
            migrationBuilder.AddColumn<Guid>("MfaRevision", "Investors", type: "uniqueidentifier", nullable: true);
            migrationBuilder.AddColumn<string>("MfaChallengeHash", "Investors", type: "varchar(64)", unicode: false, maxLength: 64, nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>("MfaChallengeExpiresAt", "Investors", type: "datetimeoffset", nullable: true);
            migrationBuilder.AddColumn<int>("MfaAttempts", "Investors", type: "int", nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<DateTimeOffset>("MfaLockedUntil", "Investors", type: "datetimeoffset", nullable: true);
            migrationBuilder.AddColumn<byte[]>("AuthVersion", "Investors", type: "rowversion", rowVersion: true, nullable: false);

            migrationBuilder.CreateIndex("IX_Investors_GoogleSubject", "Investors", "GoogleSubject", unique: true, filter: "[GoogleSubject] IS NOT NULL");
            migrationBuilder.CreateIndex("IX_Investors_MfaChallengeHash", "Investors", "MfaChallengeHash", unique: true, filter: "[MfaChallengeHash] IS NOT NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex("IX_Investors_GoogleSubject", "Investors");
            migrationBuilder.DropIndex("IX_Investors_MfaChallengeHash", "Investors");

            migrationBuilder.DropColumn("GoogleSubject", "Investors");
            migrationBuilder.DropColumn("MfaSecret", "Investors");
            migrationBuilder.DropColumn("MfaLastStep", "Investors");
            migrationBuilder.DropColumn("MfaRevision", "Investors");
            migrationBuilder.DropColumn("MfaChallengeHash", "Investors");
            migrationBuilder.DropColumn("MfaChallengeExpiresAt", "Investors");
            migrationBuilder.DropColumn("MfaAttempts", "Investors");
            migrationBuilder.DropColumn("MfaLockedUntil", "Investors");
            migrationBuilder.DropColumn("AuthVersion", "Investors");
        }
    }
}
