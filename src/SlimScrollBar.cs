using System.Windows;
using System.Windows.Markup;

/// <summary>A thin scroll bar for the panel and the menu, coloured by their "ScrollThumb" resource.</summary>
static class SlimScrollBar
{
    public const string ThumbKey = "ScrollThumb";

    /// <summary>Merge into an element's resources to restyle every scroll bar inside it.</summary>
    public static readonly ResourceDictionary Style = (ResourceDictionary)XamlReader.Parse(@"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='8'/>
    <Setter Property='MinWidth' Value='8'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Grid Background='Transparent'>
            <Track x:Name='PART_Track' IsDirectionReversed='True'>
              <Track.Thumb>
                <Thumb>
                  <Thumb.Template>
                    <ControlTemplate TargetType='Thumb'>
                      <Grid Background='Transparent'><Border Width='4' CornerRadius='2' Background='{DynamicResource ScrollThumb}'/></Grid>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>");
}
