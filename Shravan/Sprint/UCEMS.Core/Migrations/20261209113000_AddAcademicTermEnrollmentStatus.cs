using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UCEMS.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddAcademicTermEnrollmentStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EnrollmentStatus",
                table: "AcademicTerms",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AcademicTerms_EnrollmentStatus",
                table: "AcademicTerms",
                sql: "[EnrollmentStatus] IS NULL OR [EnrollmentStatus] IN ('Upcoming', 'Open', 'Closed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AcademicTerms_EnrollmentStatus",
                table: "AcademicTerms");

            migrationBuilder.DropColumn(
                name: "EnrollmentStatus",
                table: "AcademicTerms");
        }
    }
}
