using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FeeLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "branch_code_allocator",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    last_code = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_branch_code_allocator", x => x.id);
                    table.CheckConstraint("ck_allocator_last_code", "last_code BETWEEN 0 AND 999");
                    table.CheckConstraint("ck_allocator_singleton", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "branches",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    code = table.Column<string>(type: "character(3)", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_branches", x => x.id);
                    table.CheckConstraint("ck_branches_code", "code ~ '^[0-9]{3}$' AND code <> '000'");
                });

            migrationBuilder.CreateTable(
                name: "programs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_programs", x => x.id);
                    table.CheckConstraint("ck_programs_name", "btrim(name) <> ''");
                });

            migrationBuilder.CreateTable(
                name: "receipt_counters",
                columns: table => new
                {
                    branch_id = table.Column<long>(type: "bigint", nullable: false),
                    last_seq = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_receipt_counters", x => x.branch_id);
                    table.CheckConstraint("ck_receipt_counters_last_seq", "last_seq BETWEEN 0 AND 9999999");
                    table.ForeignKey(
                        name: "fk_receipt_counters_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "courses",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    program_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    fee = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_courses", x => x.id);
                    table.UniqueConstraint("ak_courses_id_program_id", x => new { x.id, x.program_id });
                    table.CheckConstraint("ck_courses_fee", "fee > 0 AND fee <= 10000000");
                    table.CheckConstraint("ck_courses_name", "btrim(name) <> ''");
                    table.ForeignKey(
                        name: "fk_courses_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "students",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    mobile = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                    branch_id = table.Column<long>(type: "bigint", nullable: false),
                    program_id = table.Column<long>(type: "bigint", nullable: false),
                    discount_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    total_fee = table.Column<long>(type: "bigint", nullable: false),
                    discount_amount = table.Column<long>(type: "bigint", nullable: false),
                    total_payable = table.Column<long>(type: "bigint", nullable: false),
                    idempotency_key = table.Column<Guid>(type: "uuid", nullable: true),
                    admitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_students", x => x.id);
                    table.UniqueConstraint("ak_students_id_program_id", x => new { x.id, x.program_id });
                    table.CheckConstraint("ck_students_discount_percent", "discount_percent BETWEEN 0 AND 100");
                    table.CheckConstraint("ck_students_discount_range", "discount_amount BETWEEN 0 AND total_fee");
                    table.CheckConstraint("ck_students_mobile", "mobile ~ '^01[3-9][0-9]{8}$'");
                    table.CheckConstraint("ck_students_name", "btrim(name) <> ''");
                    table.CheckConstraint("ck_students_payable", "total_payable = total_fee - discount_amount");
                    table.CheckConstraint("ck_students_total_fee", "total_fee > 0");
                    table.ForeignKey(
                        name: "fk_students_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_students_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "course_fee_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    course_id = table.Column<long>(type: "bigint", nullable: false),
                    old_fee = table.Column<long>(type: "bigint", nullable: false),
                    new_fee = table.Column<long>(type: "bigint", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_course_fee_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_course_fee_history_courses_course_id",
                        column: x => x.course_id,
                        principalTable: "courses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    student_id = table.Column<long>(type: "bigint", nullable: false),
                    branch_id = table.Column<long>(type: "bigint", nullable: false),
                    receipt_seq = table.Column<long>(type: "bigint", nullable: false),
                    receipt_number = table.Column<string>(type: "character(10)", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    idempotency_key = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.id);
                    table.UniqueConstraint("ak_payments_id_branch_amount", x => new { x.id, x.branch_id, x.amount });
                    table.CheckConstraint("ck_payments_amount", "amount > 0");
                    table.CheckConstraint("ck_payments_method", "method IN ('CASH','BKASH','NAGAD','CARD','BANK_TRANSFER')");
                    table.CheckConstraint("ck_payments_receipt_format", "receipt_number ~ '^[0-9]{10}$'");
                    table.CheckConstraint("ck_payments_receipt_matches_seq", "substring(receipt_number from 4)::bigint = receipt_seq");
                    table.CheckConstraint("ck_payments_seq_range", "receipt_seq BETWEEN 1 AND 9999999");
                    table.ForeignKey(
                        name: "fk_payments_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_students_student_id",
                        column: x => x.student_id,
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "student_courses",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    student_id = table.Column<long>(type: "bigint", nullable: false),
                    course_id = table.Column<long>(type: "bigint", nullable: false),
                    program_id = table.Column<long>(type: "bigint", nullable: false),
                    fee_amount = table.Column<long>(type: "bigint", nullable: false),
                    discount_amount = table.Column<long>(type: "bigint", nullable: false),
                    payable_amount = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_student_courses", x => x.id);
                    table.CheckConstraint("ck_sc_discount_range", "discount_amount BETWEEN 0 AND fee_amount");
                    table.CheckConstraint("ck_sc_fee", "fee_amount > 0");
                    table.CheckConstraint("ck_sc_payable", "payable_amount = fee_amount - discount_amount");
                    table.ForeignKey(
                        name: "fk_student_courses_courses_course_id_program_id",
                        columns: x => new { x.course_id, x.program_id },
                        principalTable: "courses",
                        principalColumns: new[] { "id", "program_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_student_courses_students_student_id_program_id",
                        columns: x => new { x.student_id, x.program_id },
                        principalTable: "students",
                        principalColumns: new[] { "id", "program_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_reversals",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    payment_id = table.Column<long>(type: "bigint", nullable: false),
                    branch_id = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_reversals", x => x.id);
                    table.CheckConstraint("ck_reversals_amount", "amount > 0");
                    table.CheckConstraint("ck_reversals_reason", "btrim(reason) <> ''");
                    table.ForeignKey(
                        name: "fk_payment_reversals_payments_payment_id_branch_id_amount",
                        columns: x => new { x.payment_id, x.branch_id, x.amount },
                        principalTable: "payments",
                        principalColumns: new[] { "id", "branch_id", "amount" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "branch_code_allocator",
                columns: new[] { "id", "last_code" },
                values: new object[] { (short)1, 0 });

            migrationBuilder.CreateIndex(
                name: "ix_branches_code",
                table: "branches",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_course_fee_history_course_id",
                table: "course_fee_history",
                column: "course_id");

            migrationBuilder.CreateIndex(
                name: "ix_courses_program_id",
                table: "courses",
                column: "program_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_reversals_branch_id_reversed_at",
                table: "payment_reversals",
                columns: new[] { "branch_id", "reversed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_reversals_payment_id",
                table: "payment_reversals",
                column: "payment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_reversals_payment_id_branch_id_amount",
                table: "payment_reversals",
                columns: new[] { "payment_id", "branch_id", "amount" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_branch_id_receipt_seq",
                table: "payments",
                columns: new[] { "branch_id", "receipt_seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_branch_id_received_at",
                table: "payments",
                columns: new[] { "branch_id", "received_at" });

            migrationBuilder.CreateIndex(
                name: "ix_payments_receipt_number",
                table: "payments",
                column: "receipt_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_student_id",
                table: "payments",
                column: "student_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_student_id_idempotency_key",
                table: "payments",
                columns: new[] { "student_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_student_courses_course_id_program_id",
                table: "student_courses",
                columns: new[] { "course_id", "program_id" });

            migrationBuilder.CreateIndex(
                name: "ix_student_courses_student_id",
                table: "student_courses",
                column: "student_id");

            migrationBuilder.CreateIndex(
                name: "ix_student_courses_student_id_course_id",
                table: "student_courses",
                columns: new[] { "student_id", "course_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_student_courses_student_id_program_id",
                table: "student_courses",
                columns: new[] { "student_id", "program_id" });

            migrationBuilder.CreateIndex(
                name: "ix_students_branch_id",
                table: "students",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_students_idempotency_key",
                table: "students",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_students_program_id",
                table: "students",
                column: "program_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "branch_code_allocator");

            migrationBuilder.DropTable(
                name: "course_fee_history");

            migrationBuilder.DropTable(
                name: "payment_reversals");

            migrationBuilder.DropTable(
                name: "receipt_counters");

            migrationBuilder.DropTable(
                name: "student_courses");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.DropTable(
                name: "courses");

            migrationBuilder.DropTable(
                name: "students");

            migrationBuilder.DropTable(
                name: "branches");

            migrationBuilder.DropTable(
                name: "programs");
        }
    }
}
