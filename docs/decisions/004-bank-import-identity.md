# 004 — Bank transaction identity

## Decision

Use the bank's transaction ID scoped by landlord and logical bank feed as the deduplication key. Validate the date, amount and canonical reference on every replay. Commit the bank row, payment, journal and allocation together. Apply exact tenant reference matching after limited whitespace and `EFT ` normalization. Keep unmatched or missing-ID rows pending; reject a known ID whose details change. A missing ID receives only a file-hash-and-row position key for safe replay of that exact file. Resolution requires an explicit, immutable review decision.

## Cost and alternatives

A file hash alone misses overlapping statements and reordered rows. Date, amount and reference alone discard genuine duplicate-looking payments. A missing ID cannot be safely merged across files. Per-feed IDs allow distinct banks to issue the same identifier. Persisting canonical references permits exact repeat checks but requires private database handling; API responses and logs report counts only. One transaction per upload makes a changed row cancel newly accepted rows in the same file; reviewers must resolve it before retrying. The importer takes a landlord transaction lock before the existing tenant payment lock, and database uniqueness remains the final boundary.

The [overlap proof](../../tests/YardLedger.IntegrationTests/BankImportTests.cs) reorders the same bank IDs, imports the same and overlapping files concurrently, and posts two receipts with identical date, amount and reference but different IDs. It checks distinct linked payments, balanced payment journal counts, allocated cents and unchanged receivables after replay. Reordering missing-ID rows is deliberately outside stable identity: their file digest and row positions change, so they stay pending for explicit review.
