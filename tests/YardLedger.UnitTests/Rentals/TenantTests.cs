using Xunit;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Rentals;

namespace YardLedger.UnitTests.Rentals;

public sealed class TenantTests
{
    [Fact]
    public void Tenant_details_and_payment_references_are_trimmed_consistently()
    {
        var tenant = new Tenant(Guid.NewGuid(), " Synthetic ", " Tenant ", " yl-001 ", " 0820000000 ", " tenant@example.test ");

        Assert.Equal("Synthetic", tenant.FirstName);
        Assert.Equal("Tenant", tenant.LastName);
        Assert.Equal("YL-001", tenant.PaymentReference);
        Assert.Equal("0820000000", tenant.PhoneNumber);
        Assert.Equal("tenant@example.test", tenant.Email);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("YL 001")]
    [InlineData("-001")]
    [InlineData("YL/001")]
    public void Ambiguous_or_empty_payment_references_are_rejected(string? reference)
    {
        Assert.Throws<DomainValidationException>(() => new Tenant(Guid.NewGuid(), "Synthetic", "Tenant", reference!));
    }

    [Fact]
    public void Names_owner_and_contact_lengths_are_validated()
    {
        var owner = Guid.NewGuid();

        Assert.Throws<DomainValidationException>(() => new Tenant(Guid.Empty, "A", "B", "YL-1"));
        Assert.Throws<DomainValidationException>(() => new Tenant(owner, " ", "B", "YL-1"));
        Assert.Throws<DomainValidationException>(() => new Tenant(owner, "A", " ", "YL-1"));
        Assert.Throws<DomainValidationException>(() => new Tenant(owner, new string('A', 101), "B", "YL-1"));
        Assert.Throws<DomainValidationException>(() => new Tenant(owner, "A", "B", new string('A', 41)));
        Assert.Throws<DomainValidationException>(() => new Tenant(owner, "A", "B", "YL-1", new string('0', 31)));
    }

    [Fact]
    public void Optional_contacts_can_be_absent()
    {
        var tenant = new Tenant(Guid.NewGuid(), "Synthetic", "Tenant", "YL-001", " ", " ");

        Assert.Null(tenant.PhoneNumber);
        Assert.Null(tenant.Email);
    }

    [Fact]
    public void Validation_exceptions_do_not_repeat_submitted_values()
    {
        var marker = "SyntheticPrivateValue/0820000000";

        var error = Assert.Throws<DomainValidationException>(() =>
            new Tenant(Guid.NewGuid(), "A", "B", marker));

        Assert.DoesNotContain(marker, error.Message);
    }
}
