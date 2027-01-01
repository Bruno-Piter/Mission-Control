using System.ComponentModel.DataAnnotations;

namespace ServiceDefaults;

public sealed class RabbitMqOptions
{
    public const string Section = "RabbitMQ";

    // Not "localhost": Windows tries IPv6 first and spends two seconds finding out nobody is there.
    [Required]
    public string Host { get; set; } = "127.0.0.1";

    public ushort Port { get; set; } = 5672;

    [Required]
    public string VirtualHost { get; set; } = "/";

    [Required]
    public string Username { get; set; } = "";

    [Required]
    public string Password { get; set; } = "";

    /// <summary>Base address of the management API. Only the console reads it.</summary>
    [Required]
    public Uri Management { get; set; } = new("http://127.0.0.1:15672");
}
