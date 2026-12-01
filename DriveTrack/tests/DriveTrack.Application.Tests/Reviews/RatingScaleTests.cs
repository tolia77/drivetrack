using DriveTrack.Domain.Reviews;

namespace DriveTrack.Application.Tests.Reviews;

public class RatingScaleTests
{
    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    public void Four_and_above_reads_as_favourable(double rating)
    {
        Assert.Equal(RatingBand.Favourable, RatingScale.Band(rating));
    }

    [Theory]
    [InlineData(3.9)]
    [InlineData(3)]
    public void Three_up_to_four_reads_as_neutral(double rating)
    {
        // Band takes a double: 3.9 must not round to 4.
        Assert.Equal(RatingBand.Neutral, RatingScale.Band(rating));
    }

    [Theory]
    [InlineData(2.9)]
    [InlineData(1)]
    public void Below_three_reads_as_unfavourable(double rating)
    {
        Assert.Equal(RatingBand.Unfavourable, RatingScale.Band(rating));
    }

    [Fact]
    public void The_scale_the_form_offers_is_the_scale_the_column_permits()
    {
        Assert.Equal(1, RatingScale.Minimum);
        Assert.Equal(5, RatingScale.Maximum);

        Assert.Equal(RatingScale.Maximum, RatingScale.Default);
        Assert.InRange(RatingScale.Default, RatingScale.Minimum, RatingScale.Maximum);
    }
}
