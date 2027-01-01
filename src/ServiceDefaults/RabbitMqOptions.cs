using System.ComponentModel.DataAnnotations;

namespace ServiceDefaults;

public sealed class RabbitMqOptions
{
    public const string Section = "RabbitMQ";

    [Required]
    public string Host { get; set; } = "localhost";

    public ushort Port { get; set; } = 5672;

    [Required]
    public string VirtualHost { get; set; } = "/";

    [Required]
    public string Username { get; set; } = "";

    [Required]
    public string Password { get; set; } = "";

    /// <summary>Base address of the management API. Only the console reads it.</summary>
    [Required]
    public Uri Management { get; set; } = new("http://localhost:15672");
}
