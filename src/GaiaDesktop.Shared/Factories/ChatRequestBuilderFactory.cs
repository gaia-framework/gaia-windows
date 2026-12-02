using System;
using GaiaDesktop.Shared.Builders;
using GaiaDesktop.Shared.Factories.Interfaces;

namespace GaiaDesktop.Shared.Factories
{
    public class ChatRequestBuilderFactory : IChatRequestBuilderFactory
    {
        private readonly DefaultChatRequestBuilder _defaultChatRequestBuilder;

        public ChatRequestBuilderFactory(
            DefaultChatRequestBuilder defaultChatRequestBuilder)
        {
            _defaultChatRequestBuilder = defaultChatRequestBuilder;
        }

        public IChatRequestBuilder GetBuilder()
        {
            return _defaultChatRequestBuilder;
        }
    }
}
