using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Authentication;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using ReportGenerator.OzmaDBApi;
using ReportGenerator.Models;
using ReportGenerator.Repositories;
using Sandwych.Reporting;
using Sandwych.Reporting.OpenDocument;

namespace ReportGenerator.Controllers
{
    [ApiController]
    public class GenerateController : BaseController
    {
        private readonly ILogger<GenerateController> logger;

        public GenerateController(ILogger<GenerateController> logger, IConfiguration configuration) : base(configuration)
        {
            this.logger = logger;
        }

        [HttpGet]
        [Route("api/{instanceName}/{schemaName}/{templateName}/generate/{fileName}.{format}")]
        public async Task<IActionResult?> GetReport(string instanceName, string schemaName, string templateName, string fileName, string format)
        {
            try
            {
                return await GenerateTemplate(instanceName, schemaName, templateName, fileName, format);
            }
            catch (Exception e)
            {
                logger.LogError(e, "Failed to generate report");

                string msg;
                if (e.InnerException != null) msg = e.InnerException.Message;
                else msg = e.Message;

                var isUnauthorized = IsUnauthorized(e);
                Response.StatusCode = isUnauthorized ? 401 : 500;

                return Json(new
                {
                    Error = isUnauthorized ? "unauthorized" : "internal",
                    Message = msg,
                });
            }
        }

        private static bool IsUnauthorized(Exception e)
        {
            for (Exception? current = e; current != null; current = current.InnerException)
            {
                if (current is AuthenticationException) return true;
            }
            return false;
        }

        private async Task<IActionResult?> GenerateTemplate(string instanceName, string schemaName, string templateName, string fileName, string format)
        {
            if (string.IsNullOrEmpty(instanceName))
            {
                throw new Exception("No InstanceName specified");
            }

            if (string.IsNullOrEmpty(schemaName))
            {
                throw new Exception("No SchemaName specified");
            }

            if (string.IsNullOrEmpty(templateName))
            {
                throw new Exception("No TemplateName specified");
            }

            if (string.IsNullOrEmpty(fileName))
            {
                throw new Exception("No FileName specified");
            }

            var paramsWithValues = new Dictionary<string, object>();
            var requestQuery = HttpContext.Request.Query;
            foreach (var queryParam in requestQuery)
            {
                paramsWithValues.Add(queryParam.Key, queryParam.Value.ToString());
            }

            ReportTemplate? template;

            using (var repository = new ReportTemplateRepository(configuration, instanceName))
            {
                template = await repository.LoadTemplate(schemaName, templateName);
            }

            if (template == null)
            {
                return NotFound("Template '" + templateName + "' not found");
            }

            var isAuthenticated = CreateTokenProcessor();
            if ((!isAuthenticated) || (TokenProcessor == null))
            {
                // return LocalRedirect(redirectIfErrorPath);
                // TODO
                throw new Exception("Unknown authorization error");
            }

            var ozmaDbApiConnector = new OzmaDBApi.OzmaDBApiConnector(configuration, instanceName, TokenProcessor);
            var checkAccess = await ozmaDbApiConnector.CheckAccess();
            if (checkAccess == HttpStatusCode.Unauthorized)
            {
                // await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                // await HttpContext.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme);
                // return LocalRedirect(redirectIfErrorPath);
                // TODO
                throw new AuthenticationException("Valid OzmaDB access token required");
            }
            var generatedReport =
                await ReportTemplateFunctions.GenerateReport(ozmaDbApiConnector, template, paramsWithValues);
            if (generatedReport != null)
            {
                FileContentResult? result = null;
                if (format == "odt")
                {
                    byte[] bytes;
                    await using (var stream = new MemoryStream())
                    {
                        await generatedReport.SaveAsync(stream);
                        bytes = stream.ToArray();
                    }
                    result = new FileContentResult(bytes,
                        new MediaTypeHeaderValue("application/vnd.oasis.opendocument.text"))
                    {
                        FileDownloadName = fileName + ".odt"
                    };
                }
                else if ((format == "pdf") || (format == "html") || (format == "txt"))
                {
                    var odtFilePath = Path.GetTempFileName();
                    var newFilePath = odtFilePath.Replace(".tmp", "." + format);
                    try
                    {
                        await generatedReport.SaveAsync(odtFilePath);
                        if (!System.IO.File.Exists(odtFilePath))
                            throw new Exception("File " + odtFilePath + " was not created");
                        try
                        {
                            var response = await FormatConverter.ConvertOdtByUnoconv(configuration, odtFilePath, format);
                            if (!System.IO.File.Exists(newFilePath))
                                throw new Exception("File " + newFilePath + " was not created. Error message: " +
                                                    response);
                            byte[] bytes = await System.IO.File.ReadAllBytesAsync(newFilePath);
                            result = new FileContentResult(bytes, FormatConverter.GetMediaType(format))
                            {
                                FileDownloadName = fileName + "." + format
                            };
                        }
                        finally
                        {
                            System.IO.File.Delete(newFilePath);
                        }
                    }
                    finally
                    {
                        System.IO.File.Delete(odtFilePath);
                    }
                }
                else
                    throw new Exception("Unsupported file format: " + format);
                return result;
            }
            return null;
        }
    }
}
