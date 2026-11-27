using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace PREACTCore.Population
{
    /// <summary>
    /// Exports synthesized PREACT household and person records to an OGC-compliant GeoPackage (.gpkg)
    /// with R-tree spatial indexing, relational person tables, and schema metadata.
    /// Compatible with .NET Standard 2.1 / C# 8.0 and QGIS/ArcGIS.
    /// </summary>
    public static class GeoPackageExporter
    {
        private const string SchemaVersion = "2.4.0";

        public static void Export(
            string outputGpkgPath,
            IReadOnlyList<SynthesizedHousehold> households,
            int srid = 4326)
        {
            if (string.IsNullOrWhiteSpace(outputGpkgPath))
                throw new ArgumentException("Output path cannot be empty.", nameof(outputGpkgPath));

            if (households == null)
                throw new ArgumentNullException(nameof(households));

            string? dir = Path.GetDirectoryName(outputGpkgPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            if (File.Exists(outputGpkgPath))
                File.Delete(outputGpkgPath);

            using (SqliteConnection connection = new SqliteConnection($"Data Source={outputGpkgPath}"))
            {
            connection.Open();

            using (SqliteTransaction transaction = connection.BeginTransaction())
            {

            InitializeGeoPackageCoreTables(connection, transaction, srid);
            CreateHouseholdsLayer(connection, transaction, srid);
            CreatePersonsTable(connection, transaction);
            CreateMetadataTable(connection, transaction);

            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            int totalPersons = 0;
            int totalVehicles = 0;

            using (SqliteCommand insertHhCmd = connection.CreateCommand())
            {
            insertHhCmd.Transaction = transaction;
            insertHhCmd.CommandText = @"
                INSERT INTO households (
                    fid, geom, household_id, category,
                    hh_lon, hh_lat, veh_lon, veh_lat,
                    total_persons, child_count, licensed_drivers, employed_count,
                    has_mobility_impaired, vehicles_available, effective_vehicles, evac_mode
                ) VALUES (
                    @fid, @geom, @household_id, @category,
                    @hh_lon, @hh_lat, @veh_lon, @veh_lat,
                    @total_persons, @child_count, @licensed_drivers, @employed_count,
                    @has_mobility_impaired, @vehicles_available, @effective_vehicles, @evac_mode
                );";

            SqliteParameter pFid = insertHhCmd.Parameters.Add("@fid", SqliteType.Integer);
            SqliteParameter pGeom = insertHhCmd.Parameters.Add("@geom", SqliteType.Blob);
            SqliteParameter pHhId = insertHhCmd.Parameters.Add("@household_id", SqliteType.Text);
            SqliteParameter pCat = insertHhCmd.Parameters.Add("@category", SqliteType.Text);
            SqliteParameter pHhLon = insertHhCmd.Parameters.Add("@hh_lon", SqliteType.Real);
            SqliteParameter pHhLat = insertHhCmd.Parameters.Add("@hh_lat", SqliteType.Real);
            SqliteParameter pVehLon = insertHhCmd.Parameters.Add("@veh_lon", SqliteType.Real);
            SqliteParameter pVehLat = insertHhCmd.Parameters.Add("@veh_lat", SqliteType.Real);
            SqliteParameter pTotPers = insertHhCmd.Parameters.Add("@total_persons", SqliteType.Integer);
            SqliteParameter pChildCnt = insertHhCmd.Parameters.Add("@child_count", SqliteType.Integer);
            SqliteParameter pLicDrv = insertHhCmd.Parameters.Add("@licensed_drivers", SqliteType.Integer);
            SqliteParameter pEmpCnt = insertHhCmd.Parameters.Add("@employed_count", SqliteType.Integer);
            SqliteParameter pHasImp = insertHhCmd.Parameters.Add("@has_mobility_impaired", SqliteType.Integer);
            SqliteParameter pVehAvail = insertHhCmd.Parameters.Add("@vehicles_available", SqliteType.Integer);
            SqliteParameter pEffVeh = insertHhCmd.Parameters.Add("@effective_vehicles", SqliteType.Integer);
            SqliteParameter pEvacMode = insertHhCmd.Parameters.Add("@evac_mode", SqliteType.Text);

            using (SqliteCommand insertRtreeCmd = connection.CreateCommand())
            {
            insertRtreeCmd.Transaction = transaction;
            insertRtreeCmd.CommandText = @"
                INSERT INTO rtree_households_geom (id, minx, maxx, miny, maxy)
                VALUES (@id, @minx, @maxx, @miny, @maxy);";

            SqliteParameter rId = insertRtreeCmd.Parameters.Add("@id", SqliteType.Integer);
            SqliteParameter rMinX = insertRtreeCmd.Parameters.Add("@minx", SqliteType.Real);
            SqliteParameter rMaxX = insertRtreeCmd.Parameters.Add("@maxx", SqliteType.Real);
            SqliteParameter rMinY = insertRtreeCmd.Parameters.Add("@miny", SqliteType.Real);
            SqliteParameter rMaxY = insertRtreeCmd.Parameters.Add("@maxy", SqliteType.Real);

            using (SqliteCommand insertPersonCmd = connection.CreateCommand())
            {
            insertPersonCmd.Transaction = transaction;
            insertPersonCmd.CommandText = @"
                INSERT INTO persons (
                    household_id, person_index, is_adult_member, age, bracket,
                    has_drivers_license, is_employed, is_mobility_impaired, daytime_location
                ) VALUES (
                    @household_id, @person_index, @is_adult_member, @age, @bracket,
                    @has_drivers_license, @is_employed, @is_mobility_impaired, @daytime_location
                );";

            SqliteParameter ppHhId = insertPersonCmd.Parameters.Add("@household_id", SqliteType.Text);
            SqliteParameter ppIdx = insertPersonCmd.Parameters.Add("@person_index", SqliteType.Integer);
            SqliteParameter ppAdult = insertPersonCmd.Parameters.Add("@is_adult_member", SqliteType.Integer);
            SqliteParameter ppAge = insertPersonCmd.Parameters.Add("@age", SqliteType.Integer);
            SqliteParameter ppBracket = insertPersonCmd.Parameters.Add("@bracket", SqliteType.Text);
            SqliteParameter ppLic = insertPersonCmd.Parameters.Add("@has_drivers_license", SqliteType.Integer);
            SqliteParameter ppEmp = insertPersonCmd.Parameters.Add("@is_employed", SqliteType.Integer);
            SqliteParameter ppImp = insertPersonCmd.Parameters.Add("@is_mobility_impaired", SqliteType.Integer);
            SqliteParameter ppDayLoc = insertPersonCmd.Parameters.Add("@daytime_location", SqliteType.Text);

            for (int i = 0; i < households.Count; i++)
            {
                SynthesizedHousehold hh = households[i];
                long fid = i + 1;

                if (hh.HouseholdLon < minX) minX = hh.HouseholdLon;
                if (hh.HouseholdLon > maxX) maxX = hh.HouseholdLon;
                if (hh.HouseholdLat < minY) minY = hh.HouseholdLat;
                if (hh.HouseholdLat > maxY) maxY = hh.HouseholdLat;

                pFid.Value = fid;
                pGeom.Value = EncodeGpkgPoint(hh.HouseholdLon, hh.HouseholdLat, srid);
                pHhId.Value = hh.HouseholdId;
                pCat.Value = hh.Category.ToString();
                pHhLon.Value = hh.HouseholdLon;
                pHhLat.Value = hh.HouseholdLat;
                pVehLon.Value = hh.VehicleLon.HasValue ? (object)hh.VehicleLon.Value : DBNull.Value;
                pVehLat.Value = hh.VehicleLat.HasValue ? (object)hh.VehicleLat.Value : DBNull.Value;
                pTotPers.Value = hh.TotalPersons;
                pChildCnt.Value = hh.ChildCount;
                pLicDrv.Value = hh.LicensedDrivers;
                pEmpCnt.Value = hh.EmployedCount;
                pHasImp.Value = hh.HasMobilityImpaired ? 1 : 0;
                pVehAvail.Value = hh.VehiclesAvailable;
                pEffVeh.Value = hh.EffectiveVehicles;
                pEvacMode.Value = hh.EvacMode.ToString();
                insertHhCmd.ExecuteNonQuery();

                rId.Value = fid;
                rMinX.Value = hh.HouseholdLon;
                rMaxX.Value = hh.HouseholdLon;
                rMinY.Value = hh.HouseholdLat;
                rMaxY.Value = hh.HouseholdLat;
                insertRtreeCmd.ExecuteNonQuery();

                for (int m = 0; m < hh.Members.Count; m++)
                {
                    PersonAgent person = hh.Members[m];
                    ppHhId.Value = hh.HouseholdId;
                    ppIdx.Value = person.PersonIndex;
                    ppAdult.Value = person.IsAdultMember ? 1 : 0;
                    ppAge.Value = person.Age;
                    ppBracket.Value = person.Bracket.ToString();
                    ppLic.Value = person.HasDriversLicense ? 1 : 0;
                    ppEmp.Value = person.IsEmployed ? 1 : 0;
                    ppImp.Value = person.IsMobilityImpaired ? 1 : 0;
                    ppDayLoc.Value = person.DaytimeLocation.ToString();
                    insertPersonCmd.ExecuteNonQuery();
                }

                totalPersons += hh.TotalPersons;
                totalVehicles += hh.VehiclesAvailable;
            }

            if (households.Count > 0)
            {
                UpdateLayerExtent(connection, transaction, "households", minX, minY, maxX, maxY);
            }

            WriteMetadata(connection, transaction, "schema_version", SchemaVersion);
            WriteMetadata(connection, transaction, "generator", "PREACTCore-RuntimeSynthesizer");
            WriteMetadata(connection, transaction, "srid", srid.ToString());
            WriteMetadata(connection, transaction, "total_households", households.Count.ToString());
            WriteMetadata(connection, transaction, "total_persons", totalPersons.ToString());
            WriteMetadata(connection, transaction, "total_vehicles", totalVehicles.ToString());

            transaction.Commit();
            }
            }
            }
            }
            }
        }

        private static void InitializeGeoPackageCoreTables(SqliteConnection conn, SqliteTransaction tx, int srid)
        {
            ExecuteNonQuery(conn, tx, "PRAGMA application_id = 1196444487;"); // 'GPKG'
            ExecuteNonQuery(conn, tx, "PRAGMA user_version = 10301;");        // GeoPackage 1.3.1

            ExecuteNonQuery(conn, tx, @"
                CREATE TABLE gpkg_spatial_ref_sys (
                    srs_name TEXT NOT NULL,
                    srs_id INTEGER NOT NULL PRIMARY KEY,
                    organization TEXT NOT NULL,
                    organization_coordsys_id INTEGER NOT NULL,
                    definition TEXT NOT NULL,
                    description TEXT
                );");

            ExecuteNonQuery(conn, tx, @"
                INSERT INTO gpkg_spatial_ref_sys (srs_name, srs_id, organization, organization_coordsys_id, definition, description)
                VALUES
                    ('Undefined Cartesian SRS', -1, 'NONE', -1, 'undefined', 'undefined cartesian coordinate reference system'),
                    ('Undefined Geographic SRS', 0, 'NONE', 0, 'undefined', 'undefined geographic coordinate reference system'),
                    ('WGS 84 geodetic', 4326, 'EPSG', 4326,
                     'GEOGCS[""WGS 84"",DATUM[""WGS_1984"",SPHEROID[""WGS 84"",6378137,298.257223563]],PRIMEM[""Greenwich"",0],UNIT[""degree"",0.0174532925199433]]',
                     'longitude/latitude coordinates in decimal degrees on the WGS 84 spheroid');");

            if (srid == 3006)
            {
                ExecuteNonQuery(conn, tx, @"
                    INSERT INTO gpkg_spatial_ref_sys (srs_name, srs_id, organization, organization_coordsys_id, definition, description)
                    VALUES (
                        'SWEREF99 TM', 3006, 'EPSG', 3006,
                        'PROJCS[""SWEREF99 TM"",GEOGCS[""SWEREF99"",DATUM[""SWEREF99"",SPHEROID[""GRS 1980"",6378137,298.257222101]],PRIMEM[""Greenwich"",0],UNIT[""degree"",0.0174532925199433]],PROJECTION[""Transverse_Mercator""],PARAMETER[""latitude_of_origin"",0],PARAMETER[""central_meridian"",15],PARAMETER[""scale_factor"",0.9996],PARAMETER[""false_easting"",500000],PARAMETER[""false_northing"",0],UNIT[""metre"",1]]',
                        'Sweden national projected coordinate system'
                    );");
            }

            ExecuteNonQuery(conn, tx, @"
                CREATE TABLE gpkg_contents (
                    table_name TEXT NOT NULL PRIMARY KEY,
                    data_type TEXT NOT NULL,
                    identifier TEXT UNIQUE,
                    description TEXT DEFAULT '',
                    last_change DATETIME NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                    min_x DOUBLE,
                    min_y DOUBLE,
                    max_x DOUBLE,
                    max_y DOUBLE,
                    srs_id INTEGER,
                    CONSTRAINT fk_gc_r_srs_id FOREIGN KEY (srs_id) REFERENCES gpkg_spatial_ref_sys(srs_id)
                );");

            ExecuteNonQuery(conn, tx, @"
                CREATE TABLE gpkg_geometry_columns (
                    table_name TEXT NOT NULL,
                    column_name TEXT NOT NULL,
                    geometry_type_name TEXT NOT NULL,
                    srs_id INTEGER NOT NULL,
                    z TINYINT NOT NULL,
                    m TINYINT NOT NULL,
                    CONSTRAINT pk_geom_cols PRIMARY KEY (table_name, column_name),
                    CONSTRAINT fk_gc_tn FOREIGN KEY (table_name) REFERENCES gpkg_contents(table_name),
                    CONSTRAINT fk_gc_srs FOREIGN KEY (srs_id) REFERENCES gpkg_spatial_ref_sys(srs_id)
                );");
        }

        private static void CreateHouseholdsLayer(SqliteConnection conn, SqliteTransaction tx, int srid)
        {
            ExecuteNonQuery(conn, tx, @"
                CREATE TABLE households (
                    fid INTEGER PRIMARY KEY AUTOINCREMENT,
                    geom BLOB NOT NULL,
                    household_id TEXT NOT NULL UNIQUE,
                    category TEXT NOT NULL,
                    hh_lon REAL NOT NULL,
                    hh_lat REAL NOT NULL,
                    veh_lon REAL,
                    veh_lat REAL,
                    total_persons INTEGER NOT NULL,
                    child_count INTEGER NOT NULL,
                    licensed_drivers INTEGER NOT NULL,
                    employed_count INTEGER NOT NULL,
                    has_mobility_impaired INTEGER NOT NULL,
                    vehicles_available INTEGER NOT NULL,
                    effective_vehicles INTEGER NOT NULL,
                    evac_mode TEXT NOT NULL
                );");

            ExecuteNonQuery(conn, tx, @"
                CREATE VIRTUAL TABLE rtree_households_geom USING rtree (
                    id, minx, maxx, miny, maxy
                );");

            ExecuteNonQuery(conn, tx, $@"
                INSERT INTO gpkg_contents (table_name, data_type, identifier, description, srs_id)
                VALUES ('households', 'features', 'households', 'PREACT synthesized households', {srid});");

            ExecuteNonQuery(conn, tx, $@"
                INSERT INTO gpkg_geometry_columns (table_name, column_name, geometry_type_name, srs_id, z, m)
                VALUES ('households', 'geom', 'POINT', {srid}, 0, 0);");
        }

        private static void CreatePersonsTable(SqliteConnection conn, SqliteTransaction tx)
        {
            ExecuteNonQuery(conn, tx, @"
                CREATE TABLE persons (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    household_id TEXT NOT NULL,
                    person_index INTEGER NOT NULL,
                    is_adult_member INTEGER NOT NULL,
                    age INTEGER NOT NULL,
                    bracket TEXT NOT NULL,
                    has_drivers_license INTEGER NOT NULL,
                    is_employed INTEGER NOT NULL,
                    is_mobility_impaired INTEGER NOT NULL,
                    daytime_location TEXT NOT NULL,
                    FOREIGN KEY (household_id) REFERENCES households(household_id)
                );");

            ExecuteNonQuery(conn, tx, "CREATE INDEX idx_persons_household_id ON persons(household_id);");

            ExecuteNonQuery(conn, tx, @"
                INSERT INTO gpkg_contents (table_name, data_type, identifier, description)
                VALUES ('persons', 'attributes', 'persons', 'Individual household members');");
        }

        private static void CreateMetadataTable(SqliteConnection conn, SqliteTransaction tx)
        {
            ExecuteNonQuery(conn, tx, @"
                CREATE TABLE preact_metadata (
                    key TEXT PRIMARY KEY,
                    value TEXT
                );");

            ExecuteNonQuery(conn, tx, @"
                INSERT INTO gpkg_contents (table_name, data_type, identifier, description)
                VALUES ('preact_metadata', 'attributes', 'preact_metadata', 'PREACT schema metadata');");
        }

        private static void UpdateLayerExtent(
            SqliteConnection conn,
            SqliteTransaction tx,
            string tableName,
            double minX,
            double minY,
            double maxX,
            double maxY)
        {
            using (SqliteCommand cmd = conn.CreateCommand())
            {
            cmd.Transaction = tx;
            cmd.CommandText = @"
                UPDATE gpkg_contents
                SET min_x = @minX, min_y = @minY, max_x = @maxX, max_y = @maxY
                WHERE table_name = @tableName;";
            cmd.Parameters.AddWithValue("@minX", minX);
            cmd.Parameters.AddWithValue("@minY", minY);
            cmd.Parameters.AddWithValue("@maxX", maxX);
            cmd.Parameters.AddWithValue("@maxY", maxY);
            cmd.Parameters.AddWithValue("@tableName", tableName);
            cmd.ExecuteNonQuery();
            }
        }

        private static void WriteMetadata(SqliteConnection conn, SqliteTransaction tx, string key, string value)
        {
            using (SqliteCommand cmd = conn.CreateCommand())
            {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO preact_metadata (key, value) VALUES (@k, @v);";
            cmd.Parameters.AddWithValue("@k", key);
            cmd.Parameters.AddWithValue("@v", value);
            cmd.ExecuteNonQuery();
            }
        }

        private static void ExecuteNonQuery(SqliteConnection conn, SqliteTransaction tx, string sql)
        {
            using (SqliteCommand cmd = conn.CreateCommand())
            {
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Encodes a 2D point into an OGC GeoPackage Standard Binary (GP header + WKB Point).
        /// </summary>
        private static byte[] EncodeGpkgPoint(double x, double y, int srid)
        {
            // 8-byte OGC GeoPackage binary header + 21-byte little-endian WKB Point = 29 bytes
            byte[] buffer = new byte[29];
            buffer[0] = 0x47; // 'G'
            buffer[1] = 0x50; // 'P'
            buffer[2] = 0x00; // Version 0
            buffer[3] = 0x01; // Flags: little-endian header, empty envelope (0)
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(4, 4), srid);

            // Standard WKB Point (.NET Standard 2.1 compatible via DoubleToInt64Bits)
            buffer[8] = 0x01; // Little-endian WKB
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(9, 4), 1u); // wkbPoint = 1
            BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(13, 8), BitConverter.DoubleToInt64Bits(x));
            BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(21, 8), BitConverter.DoubleToInt64Bits(y));

            return buffer;
        }
    }
}
