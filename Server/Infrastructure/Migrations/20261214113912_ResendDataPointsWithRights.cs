using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.IotMqtt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ResendDataPointsWithRights : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // What was marked as sent may have been refused by the event router for want of a right: the next full
            // sync states every data point again with what its use case may write. A current link is sent again; an
            // old one not withdrawn yet stays, so it is still withdrawn.
            migrationBuilder.Sql("""
                UPDATE data_point
                SET sent_properties = '{}'::jsonb,
                    last_value_sent_at = NULL,
                    linked_target_id = CASE WHEN linked_target_id = target_id THEN NULL ELSE linked_target_id END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
