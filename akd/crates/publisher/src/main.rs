//! The Publisher crate is responsible for tracking insert requests into the AKD and performing them as batches on a schedule.
//! Write permissions are needed to the underlying data stores.
//! There should only be one instance of this running at a time for a given AKD.

use akd_storage::db_config::DbConfig;
use publisher::{start_web_server, start_write_job};
use tracing::info;

#[tokio::main]
async fn main() {
    tracing_subscriber::fmt()
        .with_max_level(tracing::Level::TRACE)
        .init();

    // Read connection string from env var
    let connection_string = std::env::var("AKD_MSSQL_CONNECTION_STRING")
        .expect("AKD_MSSQL_CONNECTION_STRING must be set.");
    let db_config = DbConfig::MsSql {
        connection_string,
        pool_size: 10,
    };

    let db = db_config
        .connect()
        .await
        .expect("Failed to connect to database");
    let vrf = common::VrfStorageType::HardCodedAkdVRF;

    let write_job_handle = {
        let db = db.clone();
        tokio::spawn(async move {
            start_write_job(db, vrf).await;
        })
    };
    let web_server_handle = tokio::spawn(async move {
        start_web_server(db).await;
    });

    // Wait for both services to complete
    tokio::select! {
        _ = write_job_handle => {
            info!("Write job completed");
        }
        _ = web_server_handle => {
            info!("Web service completed");
        }
    }
}
