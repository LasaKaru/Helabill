namespace Helabill.Core.Data;

/// <summary>
/// Ordered, append-only schema migrations. Never edit a shipped migration; add a new one instead.
/// </summary>
internal static class Migrations
{
    public static IReadOnlyList<(int Version, string Sql)> All { get; } = new[]
    {
        (1, """
            CREATE TABLE Businesses (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Email TEXT, Phone TEXT, Website TEXT, Address TEXT, TaxId TEXT,
                Logo BLOB,
                BankDetails TEXT, PaymentInstructions TEXT,
                DefaultCurrency TEXT NOT NULL DEFAULT 'LKR',
                DefaultPaymentTermsDays INTEGER NOT NULL DEFAULT 14,
                DefaultEstimateValidityDays INTEGER NOT NULL DEFAULT 30,
                InvoicePrefix TEXT NOT NULL DEFAULT 'INV-',
                NextInvoiceNumber INTEGER NOT NULL DEFAULT 1,
                EstimatePrefix TEXT NOT NULL DEFAULT 'EST-',
                NextEstimateNumber INTEGER NOT NULL DEFAULT 1,
                NumberPadding INTEGER NOT NULL DEFAULT 4,
                DefaultTemplate INTEGER NOT NULL DEFAULT 0,
                BrandColor TEXT NOT NULL DEFAULT '#4F46E5',
                DefaultNotes TEXT, DefaultTerms TEXT, DefaultLateFeeNote TEXT,
                PricesIncludeTax INTEGER NOT NULL DEFAULT 0,
                EmailInvoiceSubject TEXT, EmailInvoiceBody TEXT,
                EmailEstimateSubject TEXT, EmailEstimateBody TEXT,
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE Clients (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                BusinessId INTEGER NOT NULL REFERENCES Businesses(Id) ON DELETE CASCADE,
                Name TEXT NOT NULL,
                Company TEXT, Email TEXT, Phone TEXT, Address TEXT, TaxId TEXT, Notes TEXT, Tags TEXT, Currency TEXT,
                IsDeleted INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE INDEX IX_Clients_Business ON Clients(BusinessId, IsDeleted);

            CREATE TABLE TaxRates (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                BusinessId INTEGER NOT NULL REFERENCES Businesses(Id) ON DELETE CASCADE,
                Name TEXT NOT NULL,
                Rate TEXT NOT NULL,
                IsDefault INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE Products (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                BusinessId INTEGER NOT NULL REFERENCES Businesses(Id) ON DELETE CASCADE,
                Name TEXT NOT NULL,
                Description TEXT,
                UnitPrice TEXT NOT NULL DEFAULT '0',
                Unit TEXT, Category TEXT,
                TaxRateId INTEGER REFERENCES TaxRates(Id) ON DELETE SET NULL,
                IsArchived INTEGER NOT NULL DEFAULT 0,
                IsDeleted INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IX_Products_Business ON Products(BusinessId, IsDeleted);

            CREATE TABLE Documents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                BusinessId INTEGER NOT NULL REFERENCES Businesses(Id) ON DELETE CASCADE,
                Kind INTEGER NOT NULL,
                Number TEXT NOT NULL,
                ClientId INTEGER REFERENCES Clients(Id) ON DELETE SET NULL,
                Status INTEGER NOT NULL,
                IssueDate TEXT NOT NULL,
                DueDate TEXT,
                Currency TEXT NOT NULL,
                Reference TEXT, Title TEXT, Notes TEXT, Terms TEXT, LateFeeNote TEXT,
                DiscountType INTEGER NOT NULL DEFAULT 0,
                DiscountValue TEXT NOT NULL DEFAULT '0',
                TaxInclusive INTEGER NOT NULL DEFAULT 0,
                Template INTEGER NOT NULL DEFAULT 0,
                AccentColor TEXT,
                ConvertedFromId INTEGER, ConvertedToId INTEGER,
                Version INTEGER NOT NULL DEFAULT 1,
                SentAt TEXT, PaidAt TEXT,
                Subtotal TEXT NOT NULL DEFAULT '0',
                TaxTotal TEXT NOT NULL DEFAULT '0',
                Total TEXT NOT NULL DEFAULT '0',
                AmountPaid TEXT NOT NULL DEFAULT '0',
                IsDeleted INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE INDEX IX_Documents_Business ON Documents(BusinessId, Kind, IsDeleted);
            CREATE INDEX IX_Documents_Client ON Documents(ClientId);

            CREATE TABLE LineItems (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DocumentId INTEGER NOT NULL REFERENCES Documents(Id) ON DELETE CASCADE,
                SortOrder INTEGER NOT NULL,
                ProductId INTEGER,
                Description TEXT NOT NULL,
                Details TEXT,
                Quantity TEXT NOT NULL,
                Unit TEXT,
                UnitPrice TEXT NOT NULL,
                DiscountPercent TEXT NOT NULL DEFAULT '0',
                TaxName TEXT,
                TaxRate TEXT NOT NULL DEFAULT '0'
            );
            CREATE INDEX IX_LineItems_Document ON LineItems(DocumentId);

            CREATE TABLE Payments (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DocumentId INTEGER NOT NULL REFERENCES Documents(Id) ON DELETE CASCADE,
                Date TEXT NOT NULL,
                Amount TEXT NOT NULL,
                Method INTEGER NOT NULL,
                Reference TEXT, Notes TEXT,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IX_Payments_Document ON Payments(DocumentId);

            CREATE TABLE Attachments (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DocumentId INTEGER NOT NULL REFERENCES Documents(Id) ON DELETE CASCADE,
                FileName TEXT NOT NULL,
                Size INTEGER NOT NULL,
                Data BLOB NOT NULL,
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE DocumentRevisions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DocumentId INTEGER NOT NULL REFERENCES Documents(Id) ON DELETE CASCADE,
                Version INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL,
                Total TEXT NOT NULL,
                SnapshotJson TEXT NOT NULL
            );

            CREATE TABLE Activities (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                BusinessId INTEGER NOT NULL REFERENCES Businesses(Id) ON DELETE CASCADE,
                Timestamp TEXT NOT NULL,
                Type INTEGER NOT NULL,
                Message TEXT NOT NULL,
                DocumentId INTEGER, ClientId INTEGER
            );
            CREATE INDEX IX_Activities_Business ON Activities(BusinessId, Timestamp);

            CREATE TABLE Settings (
                Key TEXT PRIMARY KEY,
                Value TEXT
            );
            """),
    };
}
