using System.ComponentModel.DataAnnotations;
using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace Erp.Documents.Rendering;

/// <summary>Almacenamiento de archivos generados (PDF...). Puerto: S3 o compatible (MinIO en local).</summary>
public interface IObjectStorage
{
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    /// <returns><c>null</c> si no existe.</returns>
    Task<Stream?> GetAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Sección <c>Documents:Storage</c>. Las credenciales van en variables de entorno o en el almacén de secretos, nunca en el repositorio.</summary>
public sealed class ObjectStorageOptions
{
    public const string SectionName = "Documents:Storage";

    /// <summary>URL del servicio compatible con S3 (p. ej. <c>http://localhost:9000</c>); vacío = S3 de AWS en <see cref="Region"/>.</summary>
    public string? ServiceUrl { get; set; }

    [Required]
    public string Region { get; set; } = "us-east-1";

    [Required]
    public string Bucket { get; set; } = "erp-documents";

    public string? AccessKey { get; set; }

    public string? SecretKey { get; set; }

    /// <summary>MinIO y la mayoría de compatibles usan rutas (<c>host/bucket/key</c>) en lugar de subdominios.</summary>
    public bool ForcePathStyle { get; set; } = true;
}

internal sealed class S3ObjectStorage : IObjectStorage, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly string _bucket;

    public S3ObjectStorage(IOptions<ObjectStorageOptions> options)
    {
        var settings = options.Value;
        var config = new AmazonS3Config { ForcePathStyle = settings.ForcePathStyle, AuthenticationRegion = settings.Region };
        if (string.IsNullOrWhiteSpace(settings.ServiceUrl))
        {
            config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(settings.Region);
        }
        else
        {
            config.ServiceURL = settings.ServiceUrl;
        }

        _client = string.IsNullOrWhiteSpace(settings.AccessKey)
            ? new AmazonS3Client(config)
            : new AmazonS3Client(new BasicAWSCredentials(settings.AccessKey, settings.SecretKey), config);
        _bucket = settings.Bucket;
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        // Sin contenido por partes: un PDF de documento cabe de sobra en una sola petición.
        await _client.PutObjectAsync(
            new PutObjectRequest { BucketName = _bucket, Key = key, InputStream = content, ContentType = contentType, AutoCloseStream = false },
            cancellationToken);
    }

    public async Task<Stream?> GetAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _client.GetObjectAsync(_bucket, key, cancellationToken);
            return response.ResponseStream;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public void Dispose() => _client.Dispose();
}
