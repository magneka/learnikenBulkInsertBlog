using Npgsql;
using Bogus;
using System.Diagnostics;
using System.Numerics;

namespace PgBulkInsert;

public class Program
{
    public static void Main(string[] args)
    {                       
        try
        {
            // Connect to PostgreSQL note port, username, password, database...
            var connectionString = "Host=bulkpostgres;Port=5432;Database=postgres;Username=LearnikenUser;Password=YouCanNeverGuess25!;SSL Mode=Prefer;Trust Server Certificate=true;Maximum Pool Size=50;";    
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            Console.WriteLine("Connected to PostgreSQL!");

            using var vendorCommand = new NpgsqlCommand(@"
                CREATE TABLE IF NOT EXISTS vendor (
                    id BIGSERIAL PRIMARY KEY,
                    name TEXT NOT NULL,
                    address TEXT NOT NULL,
                    postal_code TEXT NOT NULL,
                    postal_address TEXT NOT NULL
                );
                
                CREATE INDEX IF NOT EXISTS ix_vendor_name ON vendor(UPPER(name));
                CREATE INDEX IF NOT EXISTS ix_vendor_address ON vendor(UPPER(address));
                ", connection);
            vendorCommand.ExecuteNonQuery();
            Console.WriteLine("Vendor table and indexes created successfully!");

            using var productCommand = new NpgsqlCommand(@"
                CREATE TABLE IF NOT EXISTS product (
                    id BIGSERIAL PRIMARY KEY,
                    product_name TEXT NOT NULL,
                    price DECIMAL NOT NULL,
                    vendor_id BIGINT NOT NULL,
                    CONSTRAINT fk_vendor
                        FOREIGN KEY(vendor_id) 
                        REFERENCES vendor(id)
                );

                CREATE INDEX IF NOT EXISTS ix_product_name ON product(UPPER(product_name));", connection);
            productCommand.ExecuteNonQuery();
            Console.WriteLine("Product table and index created successfully!");

            // Generate fake data using Bogus
            var fake_vendors = new Faker<Vendor>()
                .RuleFor(v => v.Name, f => f.Company.CompanyName())
                .RuleFor(v => v.Address, f => f.Address.StreetAddress())
                .RuleFor(v => v.PostalCode, f => f.Address.ZipCode())
                .RuleFor(v => v.PostalAddress, f => f.Address.City());

            var vendors_to_generate = 500_000;
            Console.WriteLine($"Generating {vendors_to_generate:N0} vendor records...");
            var vendorsToInsert = fake_vendors.Generate(vendors_to_generate);

            var fake_products = new Faker<Product>()
                .RuleFor(p => p.ProductName, f => f.Commerce.ProductName())
                .RuleFor(p => p.Price, f => decimal.Parse(f.Commerce.Price()))
                .RuleFor(p => p.VendorId, f => f.Random.Long(1, vendors_to_generate)); // Reference existing vendors

            var products_to_generate = 1_000_000;
            Console.WriteLine($"Generating {products_to_generate:N0} product records...");
            var productsToInsert = fake_products.Generate(products_to_generate);

            Console.WriteLine("Starting bulk insert...");
            var stopwatch = new Stopwatch();
            stopwatch.Start();

            const string COPY_VENDOR_DATA = @"
                COPY vendor (name, address, postal_code, postal_address) 
                FROM STDIN (FORMAT BINARY)";
            using (var vendorImporter = connection.BeginBinaryImport(COPY_VENDOR_DATA))
            {
                foreach (var vendor in vendorsToInsert)
                {
                    vendorImporter.StartRow();
                    vendorImporter.Write(vendor.Name, NpgsqlTypes.NpgsqlDbType.Text);
                    vendorImporter.Write(vendor.Address, NpgsqlTypes.NpgsqlDbType.Text);
                    vendorImporter.Write(vendor.PostalCode, NpgsqlTypes.NpgsqlDbType.Text);
                    vendorImporter.Write(vendor.PostalAddress, NpgsqlTypes.NpgsqlDbType.Text);
                }
                vendorImporter.Complete();
            }

            const string COPY_PRODUCT_DATA = @"
                COPY product (product_name, price, vendor_id) 
                FROM STDIN (FORMAT BINARY)";
            using (var productImporter = connection.BeginBinaryImport(COPY_PRODUCT_DATA))
            {
                foreach (var product in productsToInsert)
                {
                    productImporter.StartRow();
                    productImporter.Write(product.ProductName, NpgsqlTypes.NpgsqlDbType.Text);
                    productImporter.Write(product.Price, NpgsqlTypes.NpgsqlDbType.Numeric);
                    productImporter.Write(product.VendorId, NpgsqlTypes.NpgsqlDbType.Bigint);
                }
                productImporter.Complete();
            }

            stopwatch.Stop();
            var elapsed = stopwatch.Elapsed;

            var records_inserted = productsToInsert.Count + vendorsToInsert.Count;
            Console.WriteLine($"Successfully inserted {records_inserted:N0} records in {elapsed.TotalSeconds:N2} seconds");
            Console.WriteLine($"Average insert rate: {records_inserted / elapsed.TotalSeconds:N0} records/second");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error connecting to database: {ex.Message}");
        }
    }
}

public class Vendor
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string Address { get; set; }
    public required string PostalCode { get; set; }
    public required string PostalAddress { get; set; }
}

public class Product
{
    public long Id { get; set; }
    public required string ProductName { get; set; }
    public required decimal Price { get; set; }
    public required long VendorId { get; set; }  // Foreign key to Vendor
}