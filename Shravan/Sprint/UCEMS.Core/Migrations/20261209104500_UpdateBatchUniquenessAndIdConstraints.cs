using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UCEMS.Core.Migrations
{
    /// <inheritdoc />
    public partial class UpdateBatchUniquenessAndIdConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CourseBatches_CourseId",
                table: "CourseBatches");

            migrationBuilder.DropIndex(
                name: "UQ_Term_BatchCode",
                table: "CourseBatches");

            migrationBuilder.CreateIndex(
                name: "IX_CourseBatches_TermId",
                table: "CourseBatches",
                column: "TermId");

            migrationBuilder.CreateIndex(
                name: "UQ_Course_Term_BatchCode",
                table: "CourseBatches",
                columns: new[] { "CourseId", "TermId", "BatchCode" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CourseBatches_BatchCode_NotEmpty",
                table: "CourseBatches",
                sql: "[BatchCode] <> ''");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Courses_CourseCode_NotEmpty",
                table: "Courses",
                sql: "[CourseCode] <> ''");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_StudentRollNumber_NotEmpty",
                table: "AspNetUsers",
                sql: "[StudentRollNumber] IS NULL OR [StudentRollNumber] <> ''");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AcademicTerms_TermName_NotEmpty",
                table: "AcademicTerms",
                sql: "[TermName] <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CourseBatches_TermId",
                table: "CourseBatches");

            migrationBuilder.DropIndex(
                name: "UQ_Course_Term_BatchCode",
                table: "CourseBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CourseBatches_BatchCode_NotEmpty",
                table: "CourseBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Courses_CourseCode_NotEmpty",
                table: "Courses");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_StudentRollNumber_NotEmpty",
                table: "AspNetUsers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AcademicTerms_TermName_NotEmpty",
                table: "AcademicTerms");

            migrationBuilder.CreateIndex(
                name: "IX_CourseBatches_CourseId",
                table: "CourseBatches",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "UQ_Term_BatchCode",
                table: "CourseBatches",
                columns: new[] { "TermId", "BatchCode" },
                unique: true);
        }
    }
}
