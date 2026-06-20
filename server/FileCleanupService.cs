using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

public class FileCleanupService : BackgroundService
{
    private readonly ILogger<FileCleanupService> _logger;
    private readonly string _uploadPath;

    public FileCleanupService(ILogger<FileCleanupService> logger)
    {
        _logger = logger;
        // Путь до папки с файлами: wwwroot/uploads
        _uploadPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Запуск очистки старых файлов...");
            try
            {
                if (Directory.Exists(_uploadPath))
                {
                    var files = Directory.GetFiles(_uploadPath);
                    int deletedCount = 0;
                    
                    foreach (var file in files)
                    {
                        var fileInfo = new FileInfo(file);
                        // Если файл создан более 7 дней назад — удаляем
                        if (fileInfo.CreationTime < DateTime.Now.AddDays(-7))
                        {
                            fileInfo.Delete();
                            deletedCount++;
                        }
                    }
                    _logger.LogInformation($"Очистка завершена. Удалено файлов: {deletedCount}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Ошибка при очистке файлов: {ex.Message}");
            }

            // Засыпаем ровно на 24 часа
            await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
        }
    }
}