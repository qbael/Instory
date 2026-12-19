using System;

namespace Instory.API.Exceptions;

public class BadRequestException(string message) : Exception(message);