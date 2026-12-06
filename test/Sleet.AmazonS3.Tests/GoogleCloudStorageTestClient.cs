using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.Runtime.Internal;
using Amazon.S3;
using Amazon.S3.Model;

namespace Sleet.AmazonS3.Tests
{
    /// <summary>
    /// A client for the Cloud Storage test account. Cloud Storage rejects a bucket list with any query parameter, with
    /// "Invalid query parameter: x-id", and the AWS SDK sends GET /?x-id=ListBuckets since AWSSDK.S3 4.1.4.
    /// </summary>
    public sealed class GoogleCloudStorageTestClient : AmazonS3Client
    {
        private const string OperationIdParameter = "x-id";

        public GoogleCloudStorageTestClient(string accessKeyId, string secretAccessKey, AmazonS3Config config)
            : base(accessKeyId, secretAccessKey, config)
        {
        }

        protected override void CustomizeRuntimePipeline(RuntimePipeline pipeline)
        {
            base.CustomizeRuntimePipeline(pipeline);

            // Before the signer, since the parameter is part of the signature
            pipeline.AddHandlerBefore<Signer>(new RemoveListBucketsOperationIdHandler());
        }

        private sealed class RemoveListBucketsOperationIdHandler : PipelineHandler
        {
            public override Task<T> InvokeAsync<T>(IExecutionContext executionContext)
            {
                var request = executionContext.RequestContext.Request;

                if (request.OriginalRequest is ListBucketsRequest)
                {
                    request.SubResources.Remove(OperationIdParameter);
                }

                return base.InvokeAsync<T>(executionContext);
            }
        }
    }
}
