using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IXmlTvParser
{
    EpgGuide Parse(Stream xmlStream, CancellationToken cancellationToken);
}
