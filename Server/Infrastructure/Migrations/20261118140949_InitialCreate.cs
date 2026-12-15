using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gaeco.IotMqtt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "data_point",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<string>(type: "text", nullable: false),
                    edge_node_id = table.Column<string>(type: "text", nullable: false),
                    device_id = table.Column<string>(type: "text", nullable: false),
                    metric_name = table.Column<string>(type: "text", nullable: false),
                    alias = table.Column<long>(type: "bigint", nullable: true),
                    data_type = table.Column<string>(type: "text", nullable: false),
                    unit = table.Column<string>(type: "text", nullable: true),
                    use_case_id = table.Column<string>(type: "text", nullable: false),
                    requested_target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_classification = table.Column<string>(type: "text", nullable: true),
                    manually_assigned = table.Column<bool>(type: "boolean", nullable: false),
                    assigned_by = table.Column<string>(type: "text", nullable: true),
                    online = table.Column<bool>(type: "boolean", nullable: false),
                    offline_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    birth_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_value = table.Column<string>(type: "text", nullable: true),
                    last_number = table.Column<double>(type: "double precision", nullable: true),
                    last_value_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sent_properties = table.Column<string>(type: "jsonb", nullable: false),
                    linked_target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_value_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_data_point", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "graph_batch",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    app = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    source = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    nodes = table.Column<int>(type: "integer", nullable: false),
                    relations = table.Column<int>(type: "integer", nullable: false),
                    conflicts = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_batch", x => new { x.use_case_id, x.batch_id });
                });

            migrationBuilder.CreateTable(
                name: "graph_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "graph_node",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    classification = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    status = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    property_values = table.Column<string>(type: "jsonb", nullable: false),
                    sources = table.Column<string>(type: "jsonb", nullable: false),
                    archived_by = table.Column<string>(type: "text", nullable: true, collation: "C"),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    archived_cause = table.Column<string>(type: "text", nullable: true),
                    caused_by = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_node", x => new { x.use_case_id, x.node_id });
                });

            migrationBuilder.CreateTable(
                name: "graph_node_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_node_rebuild", x => new { x.use_case_id, x.node_id });
                });

            migrationBuilder.CreateTable(
                name: "graph_relation",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    predicate = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    @object = table.Column<string>(name: "object", type: "text", nullable: false, collation: "C"),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_relation", x => new { x.use_case_id, x.subject, x.predicate, x.@object });
                });

            migrationBuilder.CreateTable(
                name: "graph_relation_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    predicate = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    @object = table.Column<string>(name: "object", type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_relation_rebuild", x => new { x.use_case_id, x.subject, x.predicate, x.@object });
                });

            migrationBuilder.CreateTable(
                name: "measurement",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    data_point_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ts = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    number = table.Column<double>(type: "double precision", nullable: true),
                    text = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_measurement", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "usecase_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "usecase_use_case",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_use_case", x => x.use_case_id);
                });

            migrationBuilder.CreateTable(
                name: "usecase_use_case_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_use_case_rebuild", x => x.use_case_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_data_point_group_id_edge_node_id_device_id",
                table: "data_point",
                columns: new[] { "group_id", "edge_node_id", "device_id" });

            migrationBuilder.CreateIndex(
                name: "IX_data_point_requested_target_id",
                table: "data_point",
                column: "requested_target_id");

            migrationBuilder.CreateIndex(
                name: "IX_data_point_target_id",
                table: "data_point",
                column: "target_id");

            migrationBuilder.CreateIndex(
                name: "IX_graph_node_use_case_id_classification",
                table: "graph_node",
                columns: new[] { "use_case_id", "classification" });

            migrationBuilder.CreateIndex(
                name: "IX_graph_relation_use_case_id_object",
                table: "graph_relation",
                columns: new[] { "use_case_id", "object" });

            migrationBuilder.CreateIndex(
                name: "IX_measurement_data_point_id_ts",
                table: "measurement",
                columns: new[] { "data_point_id", "ts" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "data_point");

            migrationBuilder.DropTable(
                name: "graph_batch");

            migrationBuilder.DropTable(
                name: "graph_checkpoint");

            migrationBuilder.DropTable(
                name: "graph_node");

            migrationBuilder.DropTable(
                name: "graph_node_rebuild");

            migrationBuilder.DropTable(
                name: "graph_relation");

            migrationBuilder.DropTable(
                name: "graph_relation_rebuild");

            migrationBuilder.DropTable(
                name: "measurement");

            migrationBuilder.DropTable(
                name: "usecase_checkpoint");

            migrationBuilder.DropTable(
                name: "usecase_use_case");

            migrationBuilder.DropTable(
                name: "usecase_use_case_rebuild");
        }
    }
}
