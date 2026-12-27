using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cosmopolite.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddUserProfileOnboardingInfo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CountryOfOriginCode",
                table: "UserProfiles",
                type: "varchar(2)",
                unicode: false,
                maxLength: 2,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "OnboardingCompletedAtUtc",
                table: "UserProfiles",
                type: "datetime(6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CountryOfOriginCode",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "OnboardingCompletedAtUtc",
                table: "UserProfiles");
        }
    }
}
